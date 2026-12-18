using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using RoomManagement.Application.Bookings;
using RoomManagement.Application.Rooms;
using RoomManagement.Application.Users;
using RoomManagement.Domain.Bookings;
using RoomManagement.Domain.Users;

namespace RoomManagement.Api.IntegrationTests;

/// <summary>Who may call what: without a login, as a member, as a facility manager and as an admin.</summary>
[Collection(ApiCollection.Name)]
public class RoleEndpointsTests(PostgresFixture postgres) : ApiTestBase(postgres)
{
    private const string Card = "04a2245b";
    private const string Reader = "reader-h2-301";

    private static readonly DateTimeOffset Start = new(2030, 6, 3, 9, 0, 0, TimeSpan.Zero);

    /// <summary>A room, a member with a booking in it, and one client for every kind of caller.</summary>
    private sealed record World(RoomDto Room, UserDto Owner, BookingDto Booking, Dictionary<string, HttpClient> Callers);

    private async Task<World> ArrangeAsync()
    {
        var room = await CreateRoomAsync();
        var (owner, ownerSession) = await RegisterAsync("jan@example.com", "Jan");
        var (member, _) = await RegisterAsync("anna@example.com", "Anna");
        var (manager, _) = await RegisterWithRoleAsync("FacilityManager");
        var booking = await CreateBookingAsync(room.Id, ownerSession.User.Id, Start, Start.AddHours(1));

        return new World(room, ownerSession.User, booking, new Dictionary<string, HttpClient>
        {
            ["anonymous"] = NewClient(),
            ["member"] = member,
            ["owner"] = owner,
            ["manager"] = manager,
            ["admin"] = Client,
        });
    }

    private static HttpRequestMessage Request(string call, World world)
    {
        var room = $"{ApiRoot}/rooms/{world.Room.Id}";
        var user = $"{ApiRoot}/users/{world.Owner.Id}";
        var booking = $"{ApiRoot}/bookings/{world.Booking.Id}";
        object roomBody = new { name = "H2.999", building = "Campus Rotkreuz", floor = 2, capacity = 8 };

        (HttpMethod Method, string Url, object? Body) target = call switch
        {
            "create room" => (HttpMethod.Post, $"{ApiRoot}/rooms", roomBody),
            "update room" => (HttpMethod.Put, room, roomBody),
            "assign reader" => (HttpMethod.Put, $"{room}/reader", new { readerId = Reader }),
            "remove reader" => (HttpMethod.Delete, $"{room}/reader", null),
            "deactivate room" => (HttpMethod.Delete, room, null),
            "activate room" => (HttpMethod.Post, $"{room}/activate", null),
            "list users" => (HttpMethod.Get, $"{ApiRoot}/users", null),
            "get user" => (HttpMethod.Get, user, null),
            "create user" => (HttpMethod.Post, $"{ApiRoot}/users", new { email = "new@example.com", displayName = "New", role = "Admin" }),
            "update user" => (HttpMethod.Put, user, new { displayName = "Jan", role = "Admin" }),
            "deactivate user" => (HttpMethod.Delete, user, null),
            "activate user" => (HttpMethod.Post, $"{user}/activate", null),
            "assign card" => (HttpMethod.Put, $"{user}/card", new { cardId = Card }),
            "remove card" => (HttpMethod.Delete, $"{user}/card", null),
            "nfc code" => (HttpMethod.Post, $"{user}/nfc-codes", null),
            "user bookings" => (HttpMethod.Get, $"{user}/bookings", null),
            "all bookings" => (HttpMethod.Get, $"{ApiRoot}/bookings", null),
            "create booking" => (HttpMethod.Post, $"{room}/bookings",
                new { userId = world.Owner.Id, start = Start.AddHours(2), end = Start.AddHours(3) }),
            "cancel booking" => (HttpMethod.Post, $"{booking}/cancel", null),
            "delete booking" => (HttpMethod.Delete, booking, null),
            _ => throw new ArgumentOutOfRangeException(nameof(call), call, "Unknown call."),
        };

        var request = new HttpRequestMessage(target.Method, target.Url);
        if (target.Body is not null)
            request.Content = JsonContent.Create(target.Body, target.Body.GetType(), options: Json);
        return request;
    }

    /// <summary>Every call that needs a login, with the callers besides the admin who may make it.</summary>
    public static TheoryData<string, string[]> ProtectedCalls => new()
    {
        { "create room", ["manager"] },
        { "update room", ["manager"] },
        { "assign reader", ["manager"] },
        { "remove reader", ["manager"] },
        { "deactivate room", ["manager"] },
        { "activate room", ["manager"] },
        { "list users", ["manager"] },
        { "get user", ["manager"] },
        { "create user", [] },
        { "update user", [] },
        { "deactivate user", [] },
        { "activate user", [] },
        { "assign card", ["owner"] },
        { "remove card", ["owner"] },
        { "nfc code", [] },
        { "user bookings", ["owner", "manager"] },
        { "all bookings", ["manager"] },
        { "create booking", ["owner", "manager"] },
        { "cancel booking", ["owner", "manager"] },
        { "delete booking", ["owner"] },
    };

    [Theory]
    [MemberData(nameof(ProtectedCalls))]
    public async Task AProtectedCall_IsRefused_ToEveryoneWhoMayNotMakeIt(string call, string[] allowed)
    {
        var world = await ArrangeAsync();

        var anonymous = await world.Callers["anonymous"].SendAsync(Request(call, world));
        await AssertProblemAsync(anonymous, HttpStatusCode.Unauthorized, "login_required");

        foreach (var caller in new[] { "member", "owner", "manager" }.Except(allowed))
        {
            var response = await world.Callers[caller].SendAsync(Request(call, world));
            await AssertProblemAsync(response, HttpStatusCode.Forbidden, "forbidden");
        }
    }

    [Theory]
    [MemberData(nameof(ProtectedCalls))]
    public async Task AProtectedCall_WorksForEveryoneWhoMayMakeIt(string call, string[] allowed)
    {
        foreach (var caller in allowed.Append("admin"))
        {
            // A fresh world for every caller, since many of the calls can only be made once.
            await DisposeAsync();
            await InitializeAsync();
            var world = await ArrangeAsync();

            var response = await world.Callers[caller].SendAsync(Request(call, world));

            Assert.True(response.IsSuccessStatusCode, $"{call} as {caller}: {(int)response.StatusCode}");
        }
    }

    [Fact]
    public async Task ARefusedCall_ChangesNothing()
    {
        var world = await ArrangeAsync();

        await world.Callers["owner"].SendAsync(Request("update user", world)); // Jan tries to make themselves admin
        await world.Callers["member"].SendAsync(Request("cancel booking", world));
        await world.Callers["anonymous"].SendAsync(Request("deactivate room", world));

        var owner = await ReadAsync<UserDto>(await Client.GetAsync($"{ApiRoot}/users/{world.Owner.Id}"));
        var booking = await ReadAsync<BookingDto>(await Client.GetAsync($"{ApiRoot}/bookings/{world.Booking.Id}"));
        var room = await ReadAsync<RoomDto>(await Client.GetAsync($"{ApiRoot}/rooms/{world.Room.Id}"));
        Assert.Equal(UserRole.Member, owner.Role);
        Assert.Equal(BookingStatus.Booked, booking.Status);
        Assert.True(room.IsActive);
    }

    [Fact]
    public async Task ANewRole_CountsFromTheNextRequest_AndSoDoesLosingIt()
    {
        var (browser, session) = await RegisterAsync();
        Task<HttpResponseMessage> ListAllAsync() => browser.GetAsync($"{ApiRoot}/bookings");
        Task<HttpResponseMessage> SetRoleAsync(string role) => Client.PutAsJsonAsync(
            $"{ApiRoot}/users/{session.User.Id}", new { displayName = "Jan", role }, Json);

        var before = await ListAllAsync();
        await SetRoleAsync("FacilityManager");
        var during = await ListAllAsync();
        await SetRoleAsync("Member");
        var after = await ListAllAsync();

        Assert.Equal(HttpStatusCode.Forbidden, before.StatusCode);
        Assert.Equal(HttpStatusCode.OK, during.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, after.StatusCode);
    }

    [Fact]
    public async Task AnAdmin_CannotLockThemselvesOut()
    {
        var admin = Assert.Single(await ReadAsync<List<UserDto>>(await Client.GetAsync($"{ApiRoot}/users?role=Admin")));

        var demote = await Client.PutAsJsonAsync($"{ApiRoot}/users/{admin.Id}", new { displayName = "Root", role = "Member" }, Json);
        var deactivate = await Client.DeleteAsync($"{ApiRoot}/users/{admin.Id}");

        await AssertProblemAsync(demote, HttpStatusCode.Conflict, "own_admin_account");
        await AssertProblemAsync(deactivate, HttpStatusCode.Conflict, "own_admin_account");
        Assert.Equal(HttpStatusCode.OK, (await Client.GetAsync($"{ApiRoot}/users")).StatusCode);
    }

    [Fact]
    public async Task AFacilityManager_RunsARoomFromCreationToReactivation()
    {
        var (manager, _) = await RegisterWithRoleAsync("FacilityManager");

        var created = await manager.PostAsJsonAsync(
            $"{ApiRoot}/rooms", new { name = "H1.100", building = "Campus Rotkreuz", floor = 1, capacity = 12 }, Json);
        var room = await ReadAsync<RoomDto>(created);
        var reader = await manager.PutAsJsonAsync($"{ApiRoot}/rooms/{room.Id}/reader", new { readerId = Reader }, Json);
        var deactivated = await manager.DeleteAsync($"{ApiRoot}/rooms/{room.Id}");
        var activated = await manager.PostAsync($"{ApiRoot}/rooms/{room.Id}/activate", content: null);

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, reader.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, deactivated.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, activated.StatusCode);
        var stored = await ReadAsync<RoomDto>(await NewClient().GetAsync($"{ApiRoot}/rooms/{room.Id}"));
        Assert.True(stored.IsActive);
        Assert.Equal(Reader, stored.ReaderId);
    }

    [Fact]
    public async Task ABookingCanBeCheckedInByHand_OnlyByAFacilityManagerOrAnAdmin()
    {
        var room = await CreateRoomAsync();
        var (owner, session) = await RegisterAsync();
        var (manager, _) = await RegisterWithRoleAsync("FacilityManager");
        var now = DateTimeOffset.UtcNow;
        var booking = await CreateBookingAsync(room.Id, session.User.Id, now.AddMinutes(-5), now.AddHours(1));
        var url = $"{ApiRoot}/bookings/{booking.Id}/check-in";

        await AssertProblemAsync(await NewClient().PostAsync(url, null), HttpStatusCode.Unauthorized, "login_required");
        await AssertProblemAsync(await owner.PostAsync(url, null), HttpStatusCode.Forbidden, "forbidden");
        Assert.Equal(HttpStatusCode.NoContent, (await manager.PostAsync(url, null)).StatusCode);
    }

    [Fact]
    public async Task TheListOfAllBookings_CanBeFiltered()
    {
        var world = await ArrangeAsync();
        var other = await CreateRoomAsync("H2.302");
        var elsewhere = await CreateBookingAsync(other.Id, world.Owner.Id, Start.AddHours(2), Start.AddHours(3));

        async Task<Guid[]> IdsAsync(string query) =>
            (await ReadAsync<List<BookingDto>>(await world.Callers["manager"].GetAsync($"{ApiRoot}/bookings{query}")))
            .Select(b => b.Id).ToArray();

        Assert.Equal([world.Booking.Id, elsewhere.Id], await IdsAsync(""));
        Assert.Equal([elsewhere.Id], await IdsAsync($"?roomId={other.Id}"));
        Assert.Equal([elsewhere.Id], await IdsAsync($"?from={Iso(Start.AddHours(1))}"));
        Assert.Empty(await IdsAsync($"?userId={Guid.NewGuid()}"));
    }

    // ---- what needs no login ----

    [Fact]
    public async Task BrowsingRoomsAndTheirTimes_NeedsNoLogin()
    {
        var world = await ArrangeAsync();
        await AssignReaderAsync(world.Room.Id, Reader);
        var anonymous = world.Callers["anonymous"];
        var room = $"{ApiRoot}/rooms/{world.Room.Id}";

        string[] urls =
        [
            $"{ApiRoot}/rooms", room, $"{ApiRoot}/rooms/by-reader/{Reader}", $"{room}/bookings", $"{room}/free-slots",
            $"{room}/availability?from={Iso(Start)}&to={Iso(Start.AddHours(1))}", $"{ApiRoot}/bookings/{world.Booking.Id}",
        ];
        foreach (var url in urls)
            Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync(url)).StatusCode);
    }
}
