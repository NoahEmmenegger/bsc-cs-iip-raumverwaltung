using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using RoomManagement.Application.Bookings;
using RoomManagement.Application.Auditing;
using RoomManagement.Application.Rooms;
using RoomManagement.Application.Terminals;
using RoomManagement.Application.Users;

namespace RoomManagement.Api.IntegrationTests;

/// <summary>A room's scanner books its own room with its API key and a matching PIN ticket.</summary>
[Collection(ApiCollection.Name)]
public class ScannerApiKeyEndpointsTests(PostgresFixture postgres) : ApiTestBase(postgres)
{
    private const string Scanner = "3f2a9c1e-7b4d-4e8a-9c0f-1a2b3c4d5e6f";
    private static readonly DateTimeOffset Start = new(2030, 6, 3, 9, 0, 0, TimeSpan.Zero);

    private static string KeyUrl(string readerId = Scanner) => $"{ApiRoot}/readers/{readerId}/api-key";

    private async Task<string> CreateKeyAsync(string readerId = Scanner)
    {
        var response = await Client.PostAsync(KeyUrl(readerId), content: null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await ReadAsync<ReaderApiKeyDto>(response)).ApiKey;
    }

    /// <summary>A room with the scanner, and a user to book it for.</summary>
    private async Task<(RoomDto Room, UserDto User)> ArrangeAsync()
    {
        var room = await CreateRoomAsync();
        await AssignReaderAsync(room.Id, Scanner);
        return (room, await CreateUserWithCardAndPinAsync("scanner@example.com", "Scanner user", "04a2245b"));
    }

    /// <summary>Books as a scanner does: without a login, with the key in the Authorization header.</summary>
    private async Task<HttpResponseMessage> BookAsync(
        Guid roomId, Guid userId, string? key, string scheme = "Bearer", HttpClient? client = null, string? ticket = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"{ApiRoot}/rooms/{roomId}/bookings")
        {
            Content = JsonContent.Create(new { userId, start = Start, end = Start.AddHours(1) }, options: Json),
        };
        if (key is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue(scheme, key);
        if (ticket is not null)
            request.Headers.Add("X-Terminal-Ticket", ticket);
        return await (client ?? NewClient()).SendAsync(request);
    }

    private async Task<string> EnterPinAsync()
    {
        var response = await NewClient().PostAsJsonAsync($"{ApiRoot}/readers/{Scanner}/authenticate",
            new { cardId = "04a2245b", pinHash = TestPin.Hash("04a2245b", "1234") }, Json);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await ReadAsync<PinAuthResult>(response);
        Assert.True(result.Granted);
        return result.Ticket!;
    }

    [Fact]
    public async Task AScanner_BooksItsOwnRoom_WithItsKeyAndTicket()
    {
        var (room, user) = await ArrangeAsync();
        var key = await CreateKeyAsync();

        var response = await BookAsync(room.Id, user.Id, key, client: Client, ticket: await EnterPinAsync());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var booking = await ReadAsync<BookingDto>(response);
        Assert.Equal(room.Id, booking.RoomId);
        Assert.Equal(user.Id, booking.UserId);
        var log = await ReadAsync<List<ActivityLogEntryDto>>(await Client.GetAsync(
            $"{ApiRoot}/activity-log?entityType=Booking&entityId={booking.Id}"));
        Assert.Equal(user.Id, Assert.Single(log).ActorUserId);
    }

    [Fact]
    public async Task AScanner_WithOnlyItsKey_CannotBookEvenWithAnAdminCookie()
    {
        var (room, user) = await ArrangeAsync();
        var key = await CreateKeyAsync();

        await AssertProblemAsync(await BookAsync(room.Id, user.Id, key), HttpStatusCode.Unauthorized, "invalid_ticket");
        await AssertProblemAsync(await BookAsync(room.Id, user.Id, key, client: Client), HttpStatusCode.Unauthorized, "invalid_ticket");
        Assert.Empty(await ReadAsync<List<BookingDto>>(await Client.GetAsync($"{ApiRoot}/rooms/{room.Id}/bookings")));
    }

    [Fact]
    public async Task AScanner_CannotBookForAnotherUserWithItsOwnTicket()
    {
        var (room, _) = await ArrangeAsync();
        var other = await CreateUserAsync("other@example.com");
        var key = await CreateKeyAsync();

        await AssertProblemAsync(await BookAsync(room.Id, other.Id, key, ticket: await EnterPinAsync()),
            HttpStatusCode.Unauthorized, "invalid_ticket");
        Assert.Empty(await ReadAsync<List<BookingDto>>(await Client.GetAsync($"{ApiRoot}/rooms/{room.Id}/bookings")));
    }

    [Fact]
    public async Task AScanner_CannotBookAnotherRoom()
    {
        var (_, user) = await ArrangeAsync();
        var other = await CreateRoomAsync("H2.302");
        var key = await CreateKeyAsync();

        var response = await BookAsync(other.Id, user.Id, key);

        await AssertProblemAsync(response, HttpStatusCode.Forbidden, "forbidden");
    }

    [Theory]
    [InlineData("")]
    [InlineData("wrong")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public async Task AWrongKey_IsRefused(string wrong)
    {
        var (room, user) = await ArrangeAsync();
        await CreateKeyAsync();

        var response = await BookAsync(room.Id, user.Id, wrong);

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "invalid_api_key");
    }

    [Fact]
    public async Task WithoutTheKeyAsABearerToken_ThereIsNoBooking()
    {
        var (room, user) = await ArrangeAsync();
        var key = await CreateKeyAsync();

        await AssertProblemAsync(await BookAsync(room.Id, user.Id, key: null), HttpStatusCode.Unauthorized, "login_required");
        await AssertProblemAsync(await BookAsync(room.Id, user.Id, key, scheme: "Basic"), HttpStatusCode.Unauthorized, "login_required");
    }

    [Fact]
    public async Task AWrongKey_IsNotRescuedByALogin()
    {
        var (room, user) = await ArrangeAsync();

        var response = await BookAsync(room.Id, user.Id, "wrong", client: Client); // the admin's cookie comes along

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "invalid_api_key");
    }

    [Fact]
    public async Task AReplacedOrRemovedKey_StopsWorking()
    {
        var (room, user) = await ArrangeAsync();
        var first = await CreateKeyAsync();
        var second = await CreateKeyAsync();

        await AssertProblemAsync(await BookAsync(room.Id, user.Id, first), HttpStatusCode.Unauthorized, "invalid_api_key");
        Assert.Equal(HttpStatusCode.NoContent, (await Client.DeleteAsync(KeyUrl())).StatusCode);
        await AssertProblemAsync(await BookAsync(room.Id, user.Id, second), HttpStatusCode.Unauthorized, "invalid_api_key");
        await AssertProblemAsync(await Client.DeleteAsync(KeyUrl()), HttpStatusCode.NotFound, "api_key_not_found");
    }

    [Fact]
    public async Task TheKey_OpensNothingButBooking()
    {
        var (room, _) = await ArrangeAsync();
        var scanner = NewClient();
        scanner.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await CreateKeyAsync());

        await AssertProblemAsync(await scanner.GetAsync($"{ApiRoot}/users"), HttpStatusCode.Unauthorized, "login_required");
        await AssertProblemAsync(await scanner.DeleteAsync($"{ApiRoot}/rooms/{room.Id}"), HttpStatusCode.Unauthorized, "login_required");
        await AssertProblemAsync(await scanner.PostAsync(KeyUrl(), null), HttpStatusCode.Unauthorized, "login_required");
    }

    [Theory]
    [InlineData("Member")]
    [InlineData("FacilityManager")]
    public async Task OnlyAnAdmin_ManagesKeys(string role)
    {
        var (browser, _) = await RegisterWithRoleAsync(role);

        await AssertProblemAsync(await browser.PostAsync(KeyUrl(), null), HttpStatusCode.Forbidden, "forbidden");
        await AssertProblemAsync(await browser.DeleteAsync(KeyUrl()), HttpStatusCode.Forbidden, "forbidden");
        await AssertProblemAsync(await NewClient().DeleteAsync(KeyUrl()), HttpStatusCode.Unauthorized, "login_required");
    }

    [Fact]
    public async Task AnInvalidScannerId_IsAValidationError()
    {
        var response = await Client.PostAsync(KeyUrl("not%20valid!"), content: null);

        await AssertValidationProblemAsync(response);
    }
}
