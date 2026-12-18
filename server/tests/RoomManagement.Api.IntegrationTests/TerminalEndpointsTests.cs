using System.Net;
using System.Net.Http.Json;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using RoomManagement.Application.Bookings;
using RoomManagement.Application.Common;
using RoomManagement.Application.Rooms;
using RoomManagement.Application.Scans;
using RoomManagement.Application.Terminals;
using RoomManagement.Application.Users;
using RoomManagement.Domain.Authentication;
using RoomManagement.Domain.Bookings;
using RoomManagement.Domain.Rooms;

namespace RoomManagement.Api.IntegrationTests;

/// <summary>
/// PIN entry, check-in and check-out at a room's terminal, and the lanes of the terminal flow from end to end. The
/// terminal talks to a host whose clock the test sets; the arranging calls go to the normal host.
/// </summary>
[Collection(ApiCollection.Name)]
public class TerminalEndpointsTests(PostgresFixture postgres) : ApiTestBase(postgres)
{
    private const string Reader = "reader-h2-301";
    private const string Card = "04a2245b";
    private const string Pin = "1234";
    private const string TicketHeader = "X-Terminal-Ticket";

    private static readonly DateTimeOffset Noon = new(2030, 6, 3, 12, 0, 0, TimeSpan.Zero);

    private readonly ManualClock _clock = new(Noon);
    private HttpClient? _terminal;

    private HttpClient Terminal => _terminal ??= Factory
        .WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IClock>();
            services.AddSingleton<IClock>(_clock);
        }))
        .CreateClient();

    /// <summary>A user who holds <see cref="Card"/> (with a PIN, unless asked not to) and a room whose reader is <see cref="Reader"/>.</summary>
    private async Task<(UserDto User, RoomDto Room)> ArrangeAsync(bool withPin = true)
    {
        var user = await CreateUserAsync("jan@example.com", "Jan Walker");
        await AssignCardAsync(user.Id, Card);
        if (withPin)
            await SetPinAsync(user.Id, Card, Pin);

        var room = await CreateRoomAsync();
        await AssignReaderAsync(room.Id, Reader);
        return (user, room);
    }

    // ---- the calls of the terminal ----

    private async Task<HttpResponseMessage> PostToReaderAsync(string path, object body, string? ticket = null, string reader = Reader)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{ApiRoot}/readers/{reader}/{path}")
        {
            Content = JsonContent.Create(body, options: Json),
        };
        if (ticket is not null)
            request.Headers.Add(TicketHeader, ticket);

        return await Terminal.SendAsync(request);
    }

    private Task<HttpResponseMessage> ScanAsync(string cardId = Card) => PostToReaderAsync("scans", new { cardId });

    private Task<HttpResponseMessage> AuthenticateAsync(string cardId = Card, string pin = Pin) =>
        PostToReaderAsync("authenticate", new { cardId, pinHash = TestPin.Hash(cardId, pin) });

    private async Task<PinAuthResult> AuthenticateResultAsync(string cardId = Card, string pin = Pin)
    {
        var response = await AuthenticateAsync(cardId, pin);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadAsync<PinAuthResult>(response);
    }

    /// <summary>The user enters the right PIN: the answer must be a grant. Returns its ticket.</summary>
    private async Task<string> EnterPinAsync(string cardId = Card)
    {
        var result = await AuthenticateResultAsync(cardId);
        Assert.True(result.Granted);
        return result.Ticket!;
    }

    private Task<HttpResponseMessage> CheckInAsync(Guid userId, string? ticket, Guid? bookingId = null) =>
        PostToReaderAsync("check-in", new { userId, bookingId }, ticket);

    private Task<HttpResponseMessage> CheckOutAsync(Guid userId, string? ticket) =>
        PostToReaderAsync("check-out", new { userId }, ticket);

    private async Task<CheckInResult> CheckInResultAsync(Guid userId, string? ticket, Guid? bookingId = null)
    {
        var response = await CheckInAsync(userId, ticket, bookingId);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadAsync<CheckInResult>(response);
    }

    private async Task<CheckOutResult> CheckOutResultAsync(Guid userId, string? ticket)
    {
        var response = await CheckOutAsync(userId, ticket);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadAsync<CheckOutResult>(response);
    }

    /// <summary>A ticket made with the key of the test host, for the cases that cannot come out of a PIN entry.</summary>
    private static string MintTicket(Guid userId, string reader, DateTimeOffset now) =>
        new HmacTerminalTicketService(Encoding.UTF8.GetBytes(ApiFactory.TicketKey))
            .Issue(userId, ReaderId.Create(reader), now).Value;

    private async Task<HttpResponseMessage> BookAtTerminalAsync(Guid roomId, Guid userId, DateTimeOffset start,
        DateTimeOffset end, string ticket)
    {
        var keyResponse = await Client.PostAsync($"{ApiRoot}/readers/{Reader}/api-key", null);
        var key = (await ReadAsync<ReaderApiKeyDto>(keyResponse)).ApiKey;
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{ApiRoot}/rooms/{roomId}/bookings")
        {
            Content = JsonContent.Create(new { userId, start, end }, options: Json),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        request.Headers.Add(TicketHeader, ticket);
        return await Terminal.SendAsync(request);
    }

    // ---- the calls to the rest of the API that the lanes use ----

    private async Task<BookingDto> GetBookingAsync(Guid id) =>
        await ReadAsync<BookingDto>(await Client.GetAsync($"{ApiRoot}/bookings/{id}"));

    private async Task<List<BookingDto>> BookingsOfAsync(Guid roomId, Guid userId, DateTimeOffset from, DateTimeOffset to) =>
        await ReadAsync<List<BookingDto>>(await Client.GetAsync(
            $"{ApiRoot}/rooms/{roomId}/bookings?userId={userId}&activeOnly=true&from={Iso(from)}&to={Iso(to)}"));

    /// <summary>The free 30-minute slots from now (the test's clock) until the end of the day.</summary>
    private async Task<RoomFreeSlotsDto> FreeSlotsAsync(Guid roomId) =>
        await ReadAsync<RoomFreeSlotsDto>(await Terminal.GetAsync($"{ApiRoot}/rooms/{roomId}/free-slots"));

    // ================= PIN entry =================

    [Fact]
    public async Task RightPin_IsGranted_WithTheUserAndATicket()
    {
        var (user, _) = await ArrangeAsync();

        var response = await AuthenticateAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadAsStringAsync();
        Assert.Contains("\"granted\":true", json);
        Assert.Contains("\"reason\":null", json);
        Assert.Contains("\"lockedUntil\":null", json);
        var result = System.Text.Json.JsonSerializer.Deserialize<PinAuthResult>(json, Json)!;
        Assert.Equal(user.Id, result.UserId);
        Assert.Equal("Jan Walker", result.UserDisplayName);
        Assert.Null(result.CheckedInBookingId);
        Assert.False(string.IsNullOrWhiteSpace(result.Ticket));
        Assert.Equal(Noon.AddMinutes(2), result.TicketExpiresAt);
    }

    [Fact]
    public async Task WrongPin_IsDeniedAsInvalidPin_WithoutATicket()
    {
        await ArrangeAsync();

        var response = await AuthenticateAsync(pin: "0000");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadAsStringAsync();
        Assert.Contains("\"granted\":false", json);
        Assert.Contains("\"reason\":\"InvalidPin\"", json);
        Assert.Contains("\"ticket\":null", json);
        Assert.Contains("\"userId\":null", json);
    }

    [Fact]
    public async Task TheFifthWrongPin_LocksForFifteenMinutes_AndEvenTheRightPinIsDeniedUntilThatEnds()
    {
        await ArrangeAsync();
        for (var i = 1; i < UserPin.MaxFailedAttempts; i++)
            Assert.Equal(PinDenialReason.InvalidPin, (await AuthenticateResultAsync(pin: "0000")).Reason);

        var locking = await AuthenticateResultAsync(pin: "0000");
        _clock.UtcNow = Noon.AddMinutes(5);
        var whileLocked = await AuthenticateResultAsync();
        _clock.UtcNow = Noon.AddMinutes(15);
        var afterwards = await AuthenticateResultAsync();

        Assert.Equal(PinDenialReason.Locked, locking.Reason);
        Assert.Equal(Noon.AddMinutes(15), locking.LockedUntil);
        Assert.Equal(PinDenialReason.Locked, whileLocked.Reason);
        Assert.Equal(Noon.AddMinutes(15), whileLocked.LockedUntil);
        Assert.Null(whileLocked.Ticket);
        Assert.True(afterwards.Granted);
    }

    [Fact]
    public async Task AWrongPinAfterALockHasEnded_LocksAgainAtOnce()
    {
        await ArrangeAsync();
        for (var i = 0; i < UserPin.MaxFailedAttempts; i++)
            await AuthenticateAsync(pin: "0000");
        _clock.UtcNow = Noon.AddMinutes(15);

        var result = await AuthenticateResultAsync(pin: "0000");

        Assert.Equal(PinDenialReason.Locked, result.Reason);
        Assert.Equal(Noon.AddMinutes(30), result.LockedUntil);
    }

    [Fact]
    public async Task ANewPin_LiftsTheLock()
    {
        var (user, _) = await ArrangeAsync();
        for (var i = 0; i < UserPin.MaxFailedAttempts; i++)
            await AuthenticateAsync(pin: "0000");
        Assert.Equal(PinDenialReason.Locked, (await AuthenticateResultAsync()).Reason);

        await SetPinAsync(user.Id, Card, "9876");

        Assert.True((await AuthenticateResultAsync(pin: "9876")).Granted);
        Assert.Equal(PinDenialReason.InvalidPin, (await AuthenticateResultAsync(pin: Pin)).Reason);
    }

    [Fact]
    public async Task UnknownCard_IsDeniedLikeAWrongPin()
    {
        await ArrangeAsync();

        var result = await AuthenticateResultAsync(cardId: "deadbeef");

        Assert.Equal(PinDenialReason.InvalidPin, result.Reason);
    }

    [Fact]
    public async Task UserWithoutAPin_IsDeniedAsPinNotSet()
    {
        await ArrangeAsync(withPin: false);

        var result = await AuthenticateResultAsync();

        Assert.Equal(PinDenialReason.PinNotSet, result.Reason);
    }

    [Fact]
    public async Task InactiveUser_IsDeniedAsUserInactive()
    {
        var (user, _) = await ArrangeAsync();
        await DeactivateAsync("users", user.Id);

        var result = await AuthenticateResultAsync();

        Assert.Equal(PinDenialReason.UserInactive, result.Reason);
    }

    [Fact]
    public async Task MalformedRequests_AreNotCountedAsAttempts_SoTheyCannotLockAnyoneOut()
    {
        await ArrangeAsync();
        for (var i = 0; i < 2 * UserPin.MaxFailedAttempts; i++)
        {
            var response = await PostToReaderAsync("authenticate", new { cardId = Card, pinHash = "1234" });
            var problem = await AssertValidationProblemAsync(response);
            Assert.Equal(["pinHash"], problem.Errors.Keys);
        }

        var result = await AuthenticateResultAsync();

        Assert.True(result.Granted);
    }

    [Fact]
    public async Task AMalformedCardId_ReturnsValidationProblem()
    {
        await ArrangeAsync();

        var response = await PostToReaderAsync("authenticate", new { cardId = "04:a2:24:5b", pinHash = TestPin.Hash(Card, Pin) });

        var problem = await AssertValidationProblemAsync(response);
        Assert.Equal(["cardId"], problem.Errors.Keys);
    }

    [Fact]
    public async Task APinEntryAtAnUnknownReader_ReturnsNotFoundProblem()
    {
        await ArrangeAsync();

        var response = await PostToReaderAsync(
            "authenticate", new { cardId = Card, pinHash = TestPin.Hash(Card, Pin) }, reader: "reader-unknown");

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "reader_not_found");
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{ "cardId": "04a2245b" }""")] // no hash
    [InlineData("""{ "pinHash": "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef" }""")] // no card
    [InlineData("""{ "cardId": 1, "pinHash": "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef" }""")]
    [InlineData("not json")]
    public async Task UnreadablePinEntry_ReturnsBadRequestProblem(string body)
    {
        await ArrangeAsync();

        var response = await Terminal.PostAsync(
            $"{ApiRoot}/readers/{Reader}/authenticate", new StringContent(body, Encoding.UTF8, "application/json"));

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "bad_request");
    }

    [Fact]
    public async Task APinEntry_ReportsTheBookingThatIsCheckedInHere()
    {
        var (user, room) = await ArrangeAsync();
        var booking = await CreateBookingAsync(room.Id, user.Id, Noon.AddMinutes(-5), Noon.AddMinutes(55));
        Assert.Null((await AuthenticateResultAsync()).CheckedInBookingId);
        await CheckInResultAsync(user.Id, await EnterPinAsync());

        var result = await AuthenticateResultAsync();

        Assert.Equal(booking.Id, result.CheckedInBookingId);
    }

    // ================= check-in =================

    [Fact]
    public async Task CheckIn_WithTheTicket_ChecksInTheBooking()
    {
        var (user, room) = await ArrangeAsync();
        var booking = await CreateBookingAsync(room.Id, user.Id, Noon.AddMinutes(5), Noon.AddMinutes(65));
        var ticket = await EnterPinAsync();

        var response = await CheckInAsync(user.Id, ticket);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadAsStringAsync();
        Assert.Contains("\"granted\":true", json);
        Assert.Contains("\"reason\":null", json);
        var result = System.Text.Json.JsonSerializer.Deserialize<CheckInResult>(json, Json)!;
        Assert.Equal(room.Id, result.RoomId);
        Assert.Equal(booking.Id, result.BookingId);
        Assert.Equal("Jan Walker", result.UserDisplayName);
        Assert.Equal(Noon, result.CheckedInAt);
        var stored = await GetBookingAsync(booking.Id);
        Assert.Equal(BookingStatus.CheckedIn, stored.Status);
        Assert.Equal(Noon, stored.CheckedInAt);
    }

    [Fact]
    public async Task CheckIn_WithoutATicket_IsRefusedWithAProblem_AndChecksNobodyIn()
    {
        var (user, room) = await ArrangeAsync();
        var booking = await CreateBookingAsync(room.Id, user.Id, Noon.AddMinutes(5), Noon.AddMinutes(65));

        var response = await CheckInAsync(user.Id, ticket: null);

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "invalid_ticket");
        Assert.Equal(BookingStatus.Booked, (await GetBookingAsync(booking.Id)).Status);
    }

    [Theory]
    [InlineData("garbage")]
    [InlineData("123.abc")]
    [InlineData("4102444800.AAAA")] // a far-away expiry without a real signature
    public async Task CheckIn_WithATicketThatIsNotOne_IsRefused(string ticket)
    {
        var (user, room) = await ArrangeAsync();
        var booking = await CreateBookingAsync(room.Id, user.Id, Noon.AddMinutes(5), Noon.AddMinutes(65));

        var response = await CheckInAsync(user.Id, ticket);

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "invalid_ticket");
        Assert.Equal(BookingStatus.Booked, (await GetBookingAsync(booking.Id)).Status);
    }

    [Fact]
    public async Task CheckIn_AnExpiredTicket_IsRefused_AndANewPinEntryGivesANewOne()
    {
        var (user, room) = await ArrangeAsync();
        await CreateBookingAsync(room.Id, user.Id, Noon.AddMinutes(5), Noon.AddMinutes(65));
        var ticket = await EnterPinAsync();
        _clock.UtcNow = Noon.AddMinutes(2); // the ticket is valid for two minutes

        var expired = await CheckInAsync(user.Id, ticket);
        var fresh = await CheckInResultAsync(user.Id, await EnterPinAsync());

        await AssertProblemAsync(expired, HttpStatusCode.Unauthorized, "invalid_ticket");
        Assert.True(fresh.Granted);
    }

    [Fact]
    public async Task CheckIn_ATicketOfAnotherUser_IsRefused_SoNobodyCanCheckInSomeoneElse()
    {
        var (user, room) = await ArrangeAsync();
        var intruder = await CreateUserWithCardAndPinAsync("anna@example.com", "Anna", "77ff0011");
        var booking = await CreateBookingAsync(room.Id, user.Id, Noon.AddMinutes(5), Noon.AddMinutes(65));
        var intrudersTicket = await EnterPinAsync("77ff0011");

        var response = await CheckInAsync(user.Id, intrudersTicket);

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "invalid_ticket");
        Assert.Equal(BookingStatus.Booked, (await GetBookingAsync(booking.Id)).Status);
        Assert.NotEqual(user.Id, intruder.Id);
    }

    [Fact]
    public async Task CheckIn_ATicketOfAnotherReader_IsRefused()
    {
        var (user, room) = await ArrangeAsync();
        await CreateBookingAsync(room.Id, user.Id, Noon.AddMinutes(5), Noon.AddMinutes(65));

        var response = await CheckInAsync(user.Id, MintTicket(user.Id, "reader-2", Noon));

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "invalid_ticket");
    }

    [Fact]
    public async Task CheckIn_WithoutABooking_IsDeniedAsNoActiveBooking_AndNothingIsCreated()
    {
        var (user, room) = await ArrangeAsync();

        var result = await CheckInResultAsync(user.Id, await EnterPinAsync());

        Assert.False(result.Granted);
        Assert.Equal(CheckInDenialReason.NoActiveBooking, result.Reason);
        Assert.Equal("Jan Walker", result.UserDisplayName);
        Assert.Equal("[]", await (await Client.GetAsync($"{ApiRoot}/rooms/{room.Id}/bookings")).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task CheckIn_Twice_IsDeniedAsAlreadyCheckedIn()
    {
        var (user, room) = await ArrangeAsync();
        await CreateBookingAsync(room.Id, user.Id, Noon.AddMinutes(5), Noon.AddMinutes(65));
        var ticket = await EnterPinAsync();
        await CheckInAsync(user.Id, ticket);

        var again = await CheckInResultAsync(user.Id, ticket);

        Assert.Equal(CheckInDenialReason.AlreadyCheckedIn, again.Reason);
    }

    [Fact]
    public async Task CheckIn_ABookingNamedByTheRequest_IsTheOneThatIsCheckedIn()
    {
        var (user, room) = await ArrangeAsync();
        var first = await CreateBookingAsync(room.Id, user.Id, Noon.AddMinutes(-30), Noon.AddMinutes(5));
        var second = await CreateBookingAsync(room.Id, user.Id, Noon.AddMinutes(5), Noon.AddMinutes(65));
        var ticket = await EnterPinAsync();

        var result = await CheckInResultAsync(user.Id, ticket, second.Id);

        Assert.Equal(second.Id, result.BookingId);
        Assert.Equal(BookingStatus.CheckedIn, (await GetBookingAsync(second.Id)).Status);
        Assert.Equal(BookingStatus.Booked, (await GetBookingAsync(first.Id)).Status);
    }

    [Fact]
    public async Task CheckIn_InAnInactiveRoom_IsDeniedAsRoomInactive()
    {
        var (user, room) = await ArrangeAsync();
        await CreateBookingAsync(room.Id, user.Id, Noon.AddMinutes(5), Noon.AddMinutes(65));
        var ticket = await EnterPinAsync();
        await DeactivateAsync("rooms", room.Id);

        var result = await CheckInResultAsync(user.Id, ticket);

        Assert.Equal(CheckInDenialReason.RoomInactive, result.Reason);
    }

    [Fact]
    public async Task CheckIn_ByAUserWhoWasDeactivatedMeanwhile_IsDeniedAsUserInactive()
    {
        var (user, room) = await ArrangeAsync();
        await CreateBookingAsync(room.Id, user.Id, Noon.AddMinutes(5), Noon.AddMinutes(65));
        var ticket = await EnterPinAsync();
        await DeactivateAsync("users", user.Id);

        var result = await CheckInResultAsync(user.Id, ticket);

        Assert.Equal(CheckInDenialReason.UserInactive, result.Reason);
    }

    [Fact]
    public async Task CheckIn_AtAnUnknownReader_ReturnsNotFoundProblem_ForAValidTicket()
    {
        var (user, _) = await ArrangeAsync();

        var response = await PostToReaderAsync(
            "check-in", new { userId = user.Id }, MintTicket(user.Id, "reader-unknown", Noon), reader: "reader-unknown");

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "reader_not_found");
    }

    [Fact]
    public async Task CheckIn_WithAnEmptyUserId_ReturnsValidationProblem()
    {
        await ArrangeAsync();

        var response = await PostToReaderAsync("check-in", new { userId = Guid.Empty });

        var problem = await AssertValidationProblemAsync(response);
        Assert.Contains("userId", problem.Errors.Keys);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{ "userId": "not-a-guid" }""")]
    [InlineData("not json")]
    public async Task CheckIn_WithAnUnreadableBody_ReturnsBadRequestProblem(string body)
    {
        await ArrangeAsync();

        var response = await Terminal.PostAsync(
            $"{ApiRoot}/readers/{Reader}/check-in", new StringContent(body, Encoding.UTF8, "application/json"));

        await AssertProblemAsync(response, HttpStatusCode.BadRequest, "bad_request");
    }

    // ================= check-out =================

    [Fact]
    public async Task CheckOut_EndsTheRunningBooking_AndTheListsShowIt()
    {
        var (user, room) = await ArrangeAsync();
        var booking = await CreateBookingAsync(room.Id, user.Id, Noon.AddMinutes(-5), Noon.AddMinutes(55));
        await CheckInResultAsync(user.Id, await EnterPinAsync());
        _clock.UtcNow = Noon.AddMinutes(20);

        var response = await CheckOutAsync(user.Id, await EnterPinAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadAsStringAsync();
        Assert.Contains("\"granted\":true", json);
        var result = System.Text.Json.JsonSerializer.Deserialize<CheckOutResult>(json, Json)!;
        Assert.Equal(booking.Id, result.BookingId);
        Assert.Equal(Noon.AddMinutes(20), result.CheckedOutAt);
        var stored = await GetBookingAsync(booking.Id);
        Assert.Equal(BookingStatus.CheckedOut, stored.Status);
        Assert.Equal(Noon.AddMinutes(20), stored.End);
        Assert.Equal(Noon.AddMinutes(20), stored.CheckedOutAt);
        Assert.Empty(await BookingsOfAsync(room.Id, user.Id, Noon.AddMinutes(30), Noon.AddMinutes(40))); // no longer active
    }

    [Fact]
    public async Task CheckOut_BeforeTheBookingBegan_CancelsIt()
    {
        var (user, room) = await ArrangeAsync();
        var booking = await CreateBookingAsync(room.Id, user.Id, Noon.AddMinutes(5), Noon.AddMinutes(65));
        await CheckInResultAsync(user.Id, await EnterPinAsync()); // early: the window opened at 11:55
        _clock.UtcNow = Noon.AddMinutes(2);

        var result = await CheckOutResultAsync(user.Id, await EnterPinAsync());

        Assert.True(result.Granted);
        var stored = await GetBookingAsync(booking.Id);
        Assert.Equal(BookingStatus.Cancelled, stored.Status);
        Assert.Equal(Noon.AddMinutes(65), stored.End);
    }

    [Fact]
    public async Task CheckOut_FreesTheRestOfTheTime_ForABookingByAnotherUser()
    {
        var (user, room) = await ArrangeAsync();
        var anna = await CreateUserAsync("anna@example.com", "Anna");
        await CreateBookingAsync(room.Id, user.Id, Noon.AddMinutes(-5), Noon.AddMinutes(55));
        await CheckInResultAsync(user.Id, await EnterPinAsync());
        var blocked = await Client.PostAsJsonAsync(
            $"{ApiRoot}/rooms/{room.Id}/bookings", new { userId = anna.Id, start = Noon.AddMinutes(20), end = Noon.AddMinutes(55) }, Json);
        _clock.UtcNow = Noon.AddMinutes(20);

        await CheckOutResultAsync(user.Id, await EnterPinAsync());
        var freed = await Client.PostAsJsonAsync(
            $"{ApiRoot}/rooms/{room.Id}/bookings", new { userId = anna.Id, start = Noon.AddMinutes(20), end = Noon.AddMinutes(55) }, Json);

        await AssertProblemAsync(blocked, HttpStatusCode.Conflict, "booking_overlap");
        Assert.Equal(HttpStatusCode.Created, freed.StatusCode);
    }

    [Fact]
    public async Task CheckOut_WithoutBeingCheckedIn_IsDeniedAsNotCheckedIn()
    {
        var (user, room) = await ArrangeAsync();
        var booking = await CreateBookingAsync(room.Id, user.Id, Noon.AddMinutes(-5), Noon.AddMinutes(55));

        var result = await CheckOutResultAsync(user.Id, await EnterPinAsync());

        Assert.False(result.Granted);
        Assert.Equal(CheckOutDenialReason.NotCheckedIn, result.Reason);
        Assert.Equal(BookingStatus.Booked, (await GetBookingAsync(booking.Id)).Status);
    }

    [Fact]
    public async Task CheckOut_Twice_IsDeniedTheSecondTime()
    {
        var (user, room) = await ArrangeAsync();
        await CreateBookingAsync(room.Id, user.Id, Noon.AddMinutes(-5), Noon.AddMinutes(55));
        await CheckInResultAsync(user.Id, await EnterPinAsync());
        _clock.UtcNow = Noon.AddMinutes(20);
        var ticket = await EnterPinAsync();
        await CheckOutResultAsync(user.Id, ticket);

        var again = await CheckOutResultAsync(user.Id, ticket);

        Assert.Equal(CheckOutDenialReason.NotCheckedIn, again.Reason);
    }

    [Fact]
    public async Task CheckOut_WithoutATicket_IsRefusedWithAProblem_AndChangesNothing()
    {
        var (user, room) = await ArrangeAsync();
        var booking = await CreateBookingAsync(room.Id, user.Id, Noon.AddMinutes(-5), Noon.AddMinutes(55));
        await CheckInResultAsync(user.Id, await EnterPinAsync());
        _clock.UtcNow = Noon.AddMinutes(20);

        var response = await CheckOutAsync(user.Id, ticket: null);

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "invalid_ticket");
        Assert.Equal(BookingStatus.CheckedIn, (await GetBookingAsync(booking.Id)).Status);
    }

    [Fact]
    public async Task CheckOut_AnExpiredTicket_IsRefused()
    {
        var (user, room) = await ArrangeAsync();
        var booking = await CreateBookingAsync(room.Id, user.Id, Noon.AddMinutes(-5), Noon.AddMinutes(55));
        await CheckInResultAsync(user.Id, await EnterPinAsync());
        var ticket = await EnterPinAsync();
        _clock.UtcNow = Noon.AddMinutes(2);

        var response = await CheckOutAsync(user.Id, ticket);

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "invalid_ticket");
        Assert.Equal(BookingStatus.CheckedIn, (await GetBookingAsync(booking.Id)).Status);
    }

    [Fact]
    public async Task CheckOut_ATicketOfAnotherUser_IsRefused_SoNobodyCanCheckOutSomeoneElse()
    {
        var (user, room) = await ArrangeAsync();
        await CreateUserWithCardAndPinAsync("anna@example.com", "Anna", "77ff0011");
        var booking = await CreateBookingAsync(room.Id, user.Id, Noon.AddMinutes(-5), Noon.AddMinutes(55));
        await CheckInResultAsync(user.Id, await EnterPinAsync());
        _clock.UtcNow = Noon.AddMinutes(20);

        var response = await CheckOutAsync(user.Id, await EnterPinAsync("77ff0011"));

        await AssertProblemAsync(response, HttpStatusCode.Unauthorized, "invalid_ticket");
        Assert.Equal(BookingStatus.CheckedIn, (await GetBookingAsync(booking.Id)).Status);
    }

    [Fact]
    public async Task CheckOut_AtAnUnknownReader_ReturnsNotFoundProblem_ForAValidTicket()
    {
        var (user, _) = await ArrangeAsync();

        var response = await PostToReaderAsync(
            "check-out", new { userId = user.Id }, MintTicket(user.Id, "reader-unknown", Noon), reader: "reader-unknown");

        await AssertProblemAsync(response, HttpStatusCode.NotFound, "reader_not_found");
    }

    [Fact]
    public async Task CheckOut_WithAnEmptyUserId_ReturnsValidationProblem()
    {
        await ArrangeAsync();

        var response = await PostToReaderAsync("check-out", new { userId = Guid.Empty });

        var problem = await AssertValidationProblemAsync(response);
        Assert.Contains("userId", problem.Errors.Keys);
    }

    // ================= the lanes of the diagram =================

    [Fact]
    public async Task Lane_Registration_TheCardIsKnownAndAcceptedOnceItHasAPin()
    {
        var user = await CreateUserAsync("jan@example.com", "Jan Walker");
        var room = await CreateRoomAsync();
        await AssignReaderAsync(room.Id, Reader);

        // 1. The user holds a new card to the terminal: nobody has it, so the terminal shows the QR code.
        var unknown = await ReadAsync<CardScanResult>(await ScanAsync());
        // 2. On the phone the user logs in to the web interface and registers the UID of the card.
        await AssignCardAsync(user.Id, Card);
        var withoutPin = await ReadAsync<CardScanResult>(await ScanAsync());
        // 3. The user defines the PIN.
        await SetPinAsync(user.Id, Card, Pin);
        var accepted = await ReadAsync<CardScanResult>(await ScanAsync());
        var entered = await AuthenticateResultAsync();

        Assert.Equal(ScanDenialReason.UserUnknown, unknown.Reason);
        Assert.Equal(ScanDenialReason.PinNotSet, withoutPin.Reason);
        Assert.True(accepted.Granted);
        Assert.Equal(room.Id, accepted.RoomId);
        Assert.True(entered.Granted);
        Assert.Equal(user.Id, entered.UserId);
    }

    [Fact]
    public async Task Lane_TerminalBooking_TheUserHasABooking_AndChecksIn()
    {
        var (user, room) = await ArrangeAsync();
        var booking = await CreateBookingAsync(room.Id, user.Id, Noon.AddMinutes(5), Noon.AddMinutes(65));

        var scan = await ReadAsync<CardScanResult>(await ScanAsync());
        var ticket = await EnterPinAsync();
        var found = await BookingsOfAsync(room.Id, user.Id, Noon, Noon.AddMinutes(10)); // "Buchung vorhanden?"
        var checkIn = await CheckInResultAsync(user.Id, ticket);

        Assert.True(scan.Granted);
        Assert.Equal(booking.Id, Assert.Single(found).Id);
        Assert.True(checkIn.Granted);
        Assert.Equal(booking.Id, checkIn.BookingId);
        Assert.Equal(BookingStatus.CheckedIn, (await GetBookingAsync(booking.Id)).Status);
    }

    [Fact]
    public async Task Lane_TerminalBooking_NoBooking_TheUserPicksFreeTimeNow_AndChecksIn()
    {
        var (user, room) = await ArrangeAsync();

        await ScanAsync();
        var ticket = await EnterPinAsync();
        var found = await BookingsOfAsync(room.Id, user.Id, Noon, Noon.AddMinutes(10)); // no booking
        var free = await FreeSlotsAsync(room.Id); // "Freie Zeiten vorhanden?": 12:00 to 22:00 UTC, the end of the day in Zurich
        var firstSlot = free.Slots[0];
        var bookResponse = await BookAtTerminalAsync(room.Id, user.Id, firstSlot.Start, firstSlot.End, ticket);
        var booked = await ReadAsync<BookingDto>(bookResponse);
        var checkIn = await CheckInResultAsync(user.Id, ticket, booked.Id); // "Gewünschte Zeit jetzt?" yes
        var freeAfter = await FreeSlotsAsync(room.Id);

        Assert.Empty(found);
        Assert.Equal(20, free.Slots.Count);
        Assert.Equal((Noon, Noon.AddMinutes(30)), (firstSlot.Start, firstSlot.End)); // the slot of the current time comes first
        Assert.Equal(HttpStatusCode.Created, bookResponse.StatusCode);
        Assert.True(checkIn.Granted);
        Assert.Equal(booked.Id, checkIn.BookingId);
        Assert.Equal(19, freeAfter.Slots.Count);
        Assert.Equal(Noon.AddMinutes(30), freeAfter.Slots[0].Start); // the booked slot is gone
    }

    [Fact]
    public async Task Lane_TerminalBooking_NoBooking_AndNoFreeTime_TheUserGetsAMessage()
    {
        var (user, room) = await ArrangeAsync();
        var other = await CreateUserAsync("anna@example.com", "Anna");
        await CreateBookingAsync(room.Id, other.Id, Noon.AddHours(-1), Noon.AddHours(11)); // until 23:00 UTC, past the end of the day

        await ScanAsync();
        await EnterPinAsync();
        var found = await BookingsOfAsync(room.Id, user.Id, Noon, Noon.AddMinutes(10));
        var free = await FreeSlotsAsync(room.Id);

        Assert.Empty(found);
        Assert.Empty(free.Slots);
    }

    [Fact]
    public async Task Lane_TerminalBooking_TheUserBooksALaterTime_AndChecksInWhenItsWindowOpens()
    {
        var (user, room) = await ArrangeAsync();
        await ScanAsync();
        var ticket = await EnterPinAsync();
        var later = Noon.AddHours(3);

        var booked = await ReadAsync<BookingDto>(await BookAtTerminalAsync(room.Id, user.Id, later, later.AddHours(1), ticket));
        var tooEarly = await CheckInResultAsync(user.Id, ticket, booked.Id); // "Gewünschte Zeit jetzt?" no
        _clock.UtcNow = booked.CheckInOpensAt; // the booking says when check-in opens
        var checkIn = await CheckInResultAsync(user.Id, await EnterPinAsync(), booked.Id);

        Assert.Equal(later.AddMinutes(-10), booked.CheckInOpensAt);
        Assert.Equal(CheckInDenialReason.NoActiveBooking, tooEarly.Reason);
        Assert.True(checkIn.Granted);
    }

    [Fact]
    public async Task Lane_CheckOut_TheUserLeavesAndTheRoomIsFree()
    {
        var (user, room) = await ArrangeAsync();
        var booking = await CreateBookingAsync(room.Id, user.Id, Noon.AddMinutes(-5), Noon.AddMinutes(55));
        await CheckInResultAsync(user.Id, await EnterPinAsync());
        _clock.UtcNow = Noon.AddMinutes(20);

        var scan = await ReadAsync<CardScanResult>(await ScanAsync());
        var entered = await AuthenticateResultAsync();
        var freeBefore = await FreeSlotsAsync(room.Id); // the booking runs 11:55 to 12:55, so 12:00 and 12:30 are taken
        var checkOut = await CheckOutResultAsync(user.Id, entered.Ticket);
        var freeAfter = await FreeSlotsAsync(room.Id); // it ended at 12:20, so 12:30 is free again

        Assert.True(scan.Granted);
        Assert.Equal(booking.Id, entered.CheckedInBookingId); // the terminal can offer check-out
        Assert.True(checkOut.Granted);
        Assert.Equal(booking.Id, checkOut.BookingId);
        Assert.Equal(Noon.AddHours(1), freeBefore.Slots[0].Start);
        Assert.Equal(Noon.AddMinutes(30), freeAfter.Slots[0].Start); // the rest of the time is free again
    }
}
