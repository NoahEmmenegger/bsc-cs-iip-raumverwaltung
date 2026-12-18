using System.Net;
using System.Net.Http.Json;
using RoomManagement.Application.Auditing;

namespace RoomManagement.Api.IntegrationTests;

/// <summary>The activity log: what is written when someone works with the API, and who may read it.</summary>
[Collection(ApiCollection.Name)]
public class ActivityLogEndpointsTests(PostgresFixture postgres) : ApiTestBase(postgres)
{
    private static readonly DateTimeOffset Future = new(2030, 6, 3, 9, 0, 0, TimeSpan.Zero);

    private async Task<List<ActivityLogEntryDto>> LogAsync(string query = "") =>
        await ReadAsync<List<ActivityLogEntryDto>>(await Client.GetAsync($"{ApiRoot}/activity-log{query}"));

    private async Task<Guid> FixtureAdminIdAsync() =>
        (await ReadAsync<List<RoomManagement.Application.Users.UserDto>>(await Client.GetAsync($"{ApiRoot}/users")))
        .Single(u => u.Email == FixtureAdminEmail).Id;

    [Fact]
    public async Task WorkDoneThroughTheApi_IsLogged_WithTheUserWhoDidIt()
    {
        var room = await CreateRoomAsync();
        var user = await CreateUserAsync();
        var booking = await CreateBookingAsync(room.Id, user.Id, Future, Future.AddHours(1));
        await Client.PostAsync($"{ApiRoot}/bookings/{booking.Id}/cancel", null);
        var admin = await FixtureAdminIdAsync();

        var ofBooking = await LogAsync($"?entityType=Booking&entityId={booking.Id}");

        Assert.Equal(["booking.cancelled", "booking.created"], ofBooking.Select(e => e.Action));
        Assert.All(ofBooking, e => Assert.Equal(admin, e.ActorUserId));
        Assert.All(ofBooking, e => Assert.Equal("Booking", e.EntityType));
        var everything = await LogAsync();
        Assert.Contains(everything, e => e.Action == "room.created" && e.EntityId == room.Id.ToString());
        Assert.Contains(everything, e => e.Action == "user.created" && e.EntityId == user.Id.ToString());
    }

    [Fact]
    public async Task ARoomRateChange_IsLogged()
    {
        var room = await CreateRoomAsync();

        await Client.PutAsJsonAsync($"{ApiRoot}/rooms/{room.Id}/rate", new { hourlyRate = 25 }, Json);

        var entry = Assert.Single(await LogAsync($"?entityId={room.Id}&entityType=room"), e => e.Action == "room.rate_changed");
        Assert.Contains("25.00", entry.Details);
    }

    [Fact]
    public async Task Filters_Limit_AndNewestFirst_Work()
    {
        var room = await CreateRoomAsync();
        await CreateUserAsync();
        var admin = await FixtureAdminIdAsync();

        var limited = await LogAsync("?limit=1");
        var byActor = await LogAsync($"?actorUserId={admin}");
        var byUnknownActor = await LogAsync($"?actorUserId={Guid.NewGuid()}");
        var all = await LogAsync();

        Assert.Single(limited);
        Assert.Equal(all[0].Id, limited[0].Id);
        Assert.Equal(all.OrderByDescending(e => e.OccurredAt).Select(e => e.Id), all.Select(e => e.Id));
        Assert.NotEmpty(byActor);
        Assert.Empty(byUnknownActor);
        Assert.Contains(all, e => e.EntityId == room.Id.ToString());
    }

    [Fact]
    public async Task ALimitOutOfRange_IsABadRequest()
    {
        await AssertValidationProblemAsync(await Client.GetAsync($"{ApiRoot}/activity-log?limit=0"));
        await AssertValidationProblemAsync(await Client.GetAsync($"{ApiRoot}/activity-log?limit=5000"));
    }

    [Fact]
    public async Task OnlyAnAdminMayRead_AFacilityManagerMayNot()
    {
        var (manager, _) = await RegisterWithRoleAsync("FacilityManager");
        var (member, _) = await RegisterAsync("jan@example.com", "Jan");

        await AssertProblemAsync(await manager.GetAsync($"{ApiRoot}/activity-log"), HttpStatusCode.Forbidden);
        await AssertProblemAsync(await member.GetAsync($"{ApiRoot}/activity-log"), HttpStatusCode.Forbidden);
        await AssertProblemAsync(await NewClient().GetAsync($"{ApiRoot}/activity-log"), HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ARoleChange_IsLogged_WithTheAdminAsActor()
    {
        var (_, session) = await RegisterAsync();
        await Client.PutAsJsonAsync($"{ApiRoot}/users/{session.User.Id}", new { displayName = "Jan", role = "FacilityManager" }, Json);
        var admin = await FixtureAdminIdAsync();

        var entry = Assert.Single(await LogAsync($"?entityId={session.User.Id}"), e => e.Action == "user.role_changed");

        Assert.Equal(admin, entry.ActorUserId);
        Assert.Contains("Member to FacilityManager", entry.Details);
    }
}
