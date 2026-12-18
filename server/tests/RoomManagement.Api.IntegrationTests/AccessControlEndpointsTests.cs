using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using RoomManagement.Application.Bookings;
using RoomManagement.Application.Users;
using RoomManagement.Domain.Bookings;

namespace RoomManagement.Api.IntegrationTests;

/// <summary>
/// Covers admin management permissions and ownership checks for cards, PINs and bookings.
/// </summary>
[Collection(ApiCollection.Name)]
public class AccessControlEndpointsTests(PostgresFixture postgres) : ApiTestBase(postgres)
{
    private const string Card = "04a2245b";

    private static readonly DateTimeOffset Start = new(2030, 6, 3, 9, 0, 0, TimeSpan.Zero);

    private static Task<HttpResponseMessage> PutCardAsync(HttpClient client, Guid userId, string cardId = Card) =>
        client.PutAsJsonAsync($"{ApiRoot}/users/{userId}/card", new { cardId }, Json);

    private static Task<HttpResponseMessage> DeleteCardAsync(HttpClient client, Guid userId) =>
        client.DeleteAsync($"{ApiRoot}/users/{userId}/card");

    private static Task<HttpResponseMessage> PutPinAsync(HttpClient client, Guid userId, string cardId = Card) =>
        client.PutAsJsonAsync($"{ApiRoot}/users/{userId}/pin", new { pinHash = TestPin.Hash(cardId, "1234") }, Json);

    private static Task<HttpResponseMessage> CancelAsync(HttpClient client, Guid bookingId) =>
        client.PostAsync($"{ApiRoot}/bookings/{bookingId}/cancel", content: null);

    private async Task<UserDto> GetUserAsync(Guid id) => await ReadAsync<UserDto>(await Client.GetAsync($"{ApiRoot}/users/{id}"));

    // ---- the card ----

    [Fact]
    public async Task ARegisteredUser_CanSetAndRemoveTheirOwnCard()
    {
        var (browser, session) = await RegisterAsync();

        var assigned = await PutCardAsync(browser, session.User.Id);
        var held = (await GetUserAsync(session.User.Id)).CardId;
        var removed = await DeleteCardAsync(browser, session.User.Id);

        Assert.Equal(HttpStatusCode.NoContent, assigned.StatusCode);
        Assert.Equal(Card, held);
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        Assert.Null((await GetUserAsync(session.User.Id)).CardId);
    }

    [Fact]
    public async Task TheCardOfARegisteredUser_CannotBeChangedWithoutALogin()
    {
        var (_, session) = await RegisterAsync();
        var userId = session.User.Id;

        var assign = await PutCardAsync(NewClient(), userId);
        var remove = await DeleteCardAsync(NewClient(), userId);

        var problem = await AssertProblemAsync(assign, HttpStatusCode.Unauthorized, "login_required");
        Assert.Equal("You have to be logged in to do this.", problem.Detail);
        await AssertProblemAsync(remove, HttpStatusCode.Unauthorized, "login_required");
        Assert.Null((await GetUserAsync(userId)).CardId);
    }

    [Fact]
    public async Task TheCardOfARegisteredUser_CannotBeChangedByAnotherUser()
    {
        var (jan, janSession) = await RegisterAsync("jan@example.com");
        var (anna, _) = await RegisterAsync("anna@example.com", "Anna");
        await PutCardAsync(jan, janSession.User.Id);

        var assign = await PutCardAsync(anna, janSession.User.Id, "ffff0002");
        var remove = await DeleteCardAsync(anna, janSession.User.Id);

        var problem = await AssertProblemAsync(assign, HttpStatusCode.Forbidden, "forbidden");
        Assert.Contains("belongs to another user", problem.Detail);
        await AssertProblemAsync(remove, HttpStatusCode.Forbidden, "forbidden");
        Assert.Equal(Card, (await GetUserAsync(janSession.User.Id)).CardId);
    }

    [Fact]
    public async Task TheCardOfAUserWithoutAPassword_NeedsAnAdmin()
    {
        var legacy = await CreateUserAsync("legacy@example.com", "Legacy");
        var (browser, _) = await RegisterAsync();

        await AssertProblemAsync(await PutCardAsync(NewClient(), legacy.Id), HttpStatusCode.Unauthorized, "login_required");
        await AssertProblemAsync(await PutCardAsync(browser, legacy.Id), HttpStatusCode.Forbidden, "forbidden");
        Assert.Equal(HttpStatusCode.NoContent, (await PutCardAsync(Client, legacy.Id)).StatusCode);
        await AssertProblemAsync(await DeleteCardAsync(NewClient(), legacy.Id), HttpStatusCode.Unauthorized, "login_required");
    }

    [Fact]
    public async Task ACardCannotBeStolenThroughAnotherUsersEndpoint_NorFromItsHolder()
    {
        var (jan, janSession) = await RegisterAsync("jan@example.com");
        var (anna, annaSession) = await RegisterAsync("anna@example.com", "Anna");
        await PutCardAsync(jan, janSession.User.Id);

        var ownEndpoint = await PutCardAsync(anna, annaSession.User.Id); // Jan's card, Anna's own endpoint
        var hisEndpoint = await PutCardAsync(anna, janSession.User.Id);

        await AssertProblemAsync(ownEndpoint, HttpStatusCode.Conflict, "card_in_use");
        await AssertProblemAsync(hisEndpoint, HttpStatusCode.Forbidden, "forbidden");
        Assert.Equal(Card, (await GetUserAsync(janSession.User.Id)).CardId);
        Assert.Null((await GetUserAsync(annaSession.User.Id)).CardId);
    }

    // ---- the PIN ----

    [Fact]
    public async Task ARegisteredUser_CanDefineTheirOwnPin()
    {
        var (browser, session) = await RegisterAsync();
        await PutCardAsync(browser, session.User.Id);

        var response = await PutPinAsync(browser, session.User.Id);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task ThePinOfARegisteredUser_CannotBeSetWithoutALogin_OrByAnotherUser()
    {
        var (jan, janSession) = await RegisterAsync("jan@example.com");
        var (anna, _) = await RegisterAsync("anna@example.com", "Anna");
        await PutCardAsync(jan, janSession.User.Id);

        var anonymous = await PutPinAsync(NewClient(), janSession.User.Id);
        var asAnna = await PutPinAsync(anna, janSession.User.Id);

        await AssertProblemAsync(anonymous, HttpStatusCode.Unauthorized, "login_required");
        await AssertProblemAsync(asAnna, HttpStatusCode.Forbidden, "forbidden");
    }

    [Fact]
    public async Task ThePinOfAUserWithoutAPassword_NeedsAnAdmin()
    {
        var legacy = await CreateUserAsync("legacy@example.com", "Legacy");
        await AssignCardAsync(legacy.Id, Card);

        await AssertProblemAsync(await PutPinAsync(NewClient(), legacy.Id), HttpStatusCode.Unauthorized, "login_required");
        Assert.Equal(HttpStatusCode.NoContent, (await PutPinAsync(Client, legacy.Id)).StatusCode);
    }

    [Fact]
    public async Task ARegisteredUser_GoesFromTheRegistrationToTheTerminal()
    {
        // The whole lane of the diagram: register in the web interface, define the card and the PIN, use the terminal.
        var room = await CreateRoomAsync();
        await AssignReaderAsync(room.Id, "reader-h2-301");
        var (browser, session) = await RegisterAsync("jan@example.com", "Jan Walker");
        await PutCardAsync(browser, session.User.Id);
        await PutPinAsync(browser, session.User.Id);

        var scan = await Client.PostAsJsonAsync($"{ApiRoot}/readers/reader-h2-301/scans", new { cardId = Card }, Json);
        var pin = await Client.PostAsJsonAsync(
            $"{ApiRoot}/readers/reader-h2-301/authenticate", new { cardId = Card, pinHash = TestPin.Hash(Card, "1234") }, Json);

        using var scanned = JsonDocument.Parse(await scan.Content.ReadAsStringAsync());
        using var authenticated = JsonDocument.Parse(await pin.Content.ReadAsStringAsync());
        Assert.True(scanned.RootElement.GetProperty("granted").GetBoolean());
        Assert.True(authenticated.RootElement.GetProperty("granted").GetBoolean());
        Assert.Equal(session.User.Id, authenticated.RootElement.GetProperty("userId").GetGuid());
        Assert.Equal("Jan Walker", authenticated.RootElement.GetProperty("userDisplayName").GetString());
    }

    [Fact]
    public async Task APinThatAnotherUserTriedToSet_DoesNotOpenTheTerminal()
    {
        var room = await CreateRoomAsync();
        await AssignReaderAsync(room.Id, "reader-h2-301");
        var (jan, janSession) = await RegisterAsync("jan@example.com");
        await PutCardAsync(jan, janSession.User.Id);
        await PutPinAsync(jan, janSession.User.Id); // 1234
        var (anna, _) = await RegisterAsync("anna@example.com", "Anna");

        var attack = await anna.PutAsJsonAsync(
            $"{ApiRoot}/users/{janSession.User.Id}/pin", new { pinHash = TestPin.Hash(Card, "9999") }, Json);
        var with9999 = await Client.PostAsJsonAsync(
            $"{ApiRoot}/readers/reader-h2-301/authenticate", new { cardId = Card, pinHash = TestPin.Hash(Card, "9999") }, Json);
        var with1234 = await Client.PostAsJsonAsync(
            $"{ApiRoot}/readers/reader-h2-301/authenticate", new { cardId = Card, pinHash = TestPin.Hash(Card, "1234") }, Json);

        Assert.Equal(HttpStatusCode.Forbidden, attack.StatusCode);
        using var refused = JsonDocument.Parse(await with9999.Content.ReadAsStringAsync());
        using var granted = JsonDocument.Parse(await with1234.Content.ReadAsStringAsync());
        Assert.False(refused.RootElement.GetProperty("granted").GetBoolean());
        Assert.True(granted.RootElement.GetProperty("granted").GetBoolean());
    }

    // ---- cancelling a booking ----

    [Fact]
    public async Task ARegularUserCanOnlyCancelTheirOwnBookingsOfRegisteredUsers()
    {
        var room = await CreateRoomAsync();
        var (jan, janSession) = await RegisterAsync("jan@example.com");
        var (anna, _) = await RegisterAsync("anna@example.com", "Anna");
        var booking = await CreateBookingAsync(room.Id, janSession.User.Id, Start, Start.AddHours(1));

        var anonymous = await CancelAsync(NewClient(), booking.Id);
        var asAnna = await CancelAsync(anna, booking.Id);
        var status = async () => (await ReadAsync<BookingDto>(await Client.GetAsync($"{ApiRoot}/bookings/{booking.Id}"))).Status;
        var untouched = await status();
        var asJan = await CancelAsync(jan, booking.Id);

        await AssertProblemAsync(anonymous, HttpStatusCode.Unauthorized, "login_required");
        await AssertProblemAsync(asAnna, HttpStatusCode.Forbidden, "forbidden");
        Assert.Equal(BookingStatus.Booked, untouched);
        Assert.Equal(HttpStatusCode.NoContent, asJan.StatusCode);
        Assert.Equal(BookingStatus.Cancelled, await status());
    }

    [Fact]
    public async Task TheBookingOfAUserWithoutAPassword_NeedsAnAdmin()
    {
        var room = await CreateRoomAsync();
        var legacy = await CreateUserAsync("legacy@example.com", "Legacy");
        var booking = await CreateBookingAsync(room.Id, legacy.Id, Start, Start.AddHours(1));

        await AssertProblemAsync(await CancelAsync(NewClient(), booking.Id), HttpStatusCode.Unauthorized, "login_required");
        Assert.Equal(HttpStatusCode.NoContent, (await CancelAsync(Client, booking.Id)).StatusCode);
    }

    // ---- administrative access ----

    [Fact]
    public async Task ManagementRoutes_RequireAnAdmin()
    {
        var room = await CreateRoomAsync();
        var (member, session) = await RegisterAsync();
        var anonymous = NewClient();
        var booking = await CreateBookingAsync(room.Id, session.User.Id, Start, Start.AddHours(1));

        await AssertProblemAsync(await anonymous.GetAsync($"{ApiRoot}/users"), HttpStatusCode.Unauthorized, "login_required");
        await AssertProblemAsync(await member.GetAsync($"{ApiRoot}/users/{session.User.Id}"), HttpStatusCode.Forbidden, "forbidden");
        await AssertProblemAsync(await member.PutAsJsonAsync($"{ApiRoot}/users/{session.User.Id}",
            new { displayName = "Jan", role = "Admin" }, Json), HttpStatusCode.Forbidden, "forbidden");
        await AssertProblemAsync(await anonymous.DeleteAsync($"{ApiRoot}/rooms/{room.Id}"), HttpStatusCode.Unauthorized, "login_required");
        await AssertProblemAsync(await member.PutAsJsonAsync($"{ApiRoot}/rooms/{room.Id}/reader",
            new { readerId = "reader-h2-301" }, Json), HttpStatusCode.Forbidden, "forbidden");
        await AssertProblemAsync(await member.PostAsync($"{ApiRoot}/bookings/{booking.Id}/check-in", null),
            HttpStatusCode.Forbidden, "forbidden");
        await AssertProblemAsync(await member.PostAsync($"{ApiRoot}/users/{session.User.Id}/nfc-codes", null),
            HttpStatusCode.Forbidden, "forbidden");

        Assert.Equal(HttpStatusCode.OK, (await member.GetAsync($"{ApiRoot}/users/{session.User.Id}/bookings")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync($"{ApiRoot}/rooms/{room.Id}/bookings")).StatusCode);

        var promoted = await Client.PutAsJsonAsync($"{ApiRoot}/users/{session.User.Id}",
            new { displayName = "Jan", role = "Admin" }, Json);
        Assert.Equal(HttpStatusCode.OK, promoted.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await member.GetAsync($"{ApiRoot}/users")).StatusCode);
    }

    [Fact]
    public async Task AnAdminCanManageACardAndCancelABookingForARegisteredUser()
    {
        var room = await CreateRoomAsync();
        var (_, session) = await RegisterAsync();
        var booking = await CreateBookingAsync(room.Id, session.User.Id, Start, Start.AddHours(1));

        Assert.Equal(HttpStatusCode.NoContent, (await PutCardAsync(Client, session.User.Id)).StatusCode);
        Assert.Equal(Card, (await GetUserAsync(session.User.Id)).CardId);
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteCardAsync(Client, session.User.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await CancelAsync(Client, booking.Id)).StatusCode);
    }

    [Fact]
    public async Task ABookingForARegisteredUser_NeedsALogin()
    {
        var room = await CreateRoomAsync();
        var (owner, session) = await RegisterAsync();
        var body = new { userId = session.User.Id, start = Start, end = Start.AddHours(1) };

        var anonymous = await NewClient().PostAsJsonAsync($"{ApiRoot}/rooms/{room.Id}/bookings", body, Json);
        var asOwner = await owner.PostAsJsonAsync($"{ApiRoot}/rooms/{room.Id}/bookings", body, Json);

        await AssertProblemAsync(anonymous, HttpStatusCode.Unauthorized, "login_required");
        Assert.Equal(HttpStatusCode.Created, asOwner.StatusCode);
    }

    [Fact]
    public async Task AnInvalidBody_IsABadRequest_BeforeAnyoneIsAskedWhoTheyAre()
    {
        var (_, session) = await RegisterAsync();

        var response = await PutCardAsync(NewClient(), session.User.Id, "not a valid card!");

        await AssertValidationProblemAsync(response);
    }

    [Fact]
    public async Task AnUnknownUser_IsNotFound_WhoeverAsks()
    {
        var (browser, _) = await RegisterAsync();

        await AssertProblemAsync(await PutCardAsync(NewClient(), Guid.NewGuid()), HttpStatusCode.NotFound, "user_not_found");
        await AssertProblemAsync(await PutCardAsync(browser, Guid.NewGuid()), HttpStatusCode.NotFound, "user_not_found");
        await AssertProblemAsync(await PutPinAsync(NewClient(), Guid.NewGuid()), HttpStatusCode.NotFound, "user_not_found");
        await AssertProblemAsync(await DeleteCardAsync(NewClient(), Guid.NewGuid()), HttpStatusCode.NotFound, "user_not_found");
    }
}
