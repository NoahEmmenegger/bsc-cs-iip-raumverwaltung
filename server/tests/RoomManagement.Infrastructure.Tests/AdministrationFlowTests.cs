using Microsoft.Extensions.DependencyInjection;
using RoomManagement.Application.Authentication;
using RoomManagement.Application.Bookings;
using RoomManagement.Application.Common;
using RoomManagement.Domain.Users;
using RoomManagement.Infrastructure.Persistence;

namespace RoomManagement.Infrastructure.Tests;

/// <summary>The configured admin, roles and the list of all bookings, against a real database.</summary>
[Collection(PostgresCollection.Name)]
public class AdministrationFlowTests(PostgresFixture postgres) : DatabaseTestBase(postgres)
{
    private static readonly AdminAccount Admin = new("admin@example.com", "configured password");

    private Task<Result> EnsureAdminAsync(AdminAccount account) =>
        Run<EnsureAdminHandler, Result>(handler => handler.HandleAsync(account, Ct));

    private Task<Result<StartedSession>> LogInAsync(string password) =>
        Run<LoginHandler, Result<StartedSession>>(
            handler => handler.HandleAsync(new LoginRequest(Admin.Email, password), Ct));

    [Fact]
    public async Task TheConfiguredAdmin_CanLogIn_AndRunningAgainIsHarmless()
    {
        var first = await EnsureAdminAsync(Admin);
        var second = await EnsureAdminAsync(Admin);
        var login = await LogInAsync(Admin.Password);

        Assert.True(first.IsSuccess, first.Error?.Message);
        Assert.True(second.IsSuccess, second.Error?.Message);
        Assert.Equal(UserRole.Admin, login.Value.Session.User.Role);
    }

    [Fact]
    public async Task ANewConfiguredPassword_ReplacesTheOldOne_AndEndsTheSessions()
    {
        await EnsureAdminAsync(Admin);
        var old = (await LogInAsync(Admin.Password)).Value.Token;

        await EnsureAdminAsync(Admin with { Password = "a newer password" });

        Assert.Null(await Run<SessionAuthenticator, SessionDto?>(a => a.AuthenticateAsync(old, Ct)));
        Assert.False((await LogInAsync(Admin.Password)).IsSuccess);
        Assert.True((await LogInAsync("a newer password")).IsSuccess);
    }

    [Fact]
    public async Task TheFacilityManagerRole_IsStoredAndReadBack()
    {
        var manager = NewUser(role: UserRole.FacilityManager);
        await SeedAsync(manager);

        var loaded = await InScope(async sp => await sp.GetRequiredService<AppDbContext>().Users.FindAsync(manager.Id));

        Assert.Equal(UserRole.FacilityManager, loaded!.Role);
    }

    [Fact]
    public async Task ListBookings_CoversEveryRoomAndUser_AndCanBeNarrowed()
    {
        var room = NewRoom("H2.301", reader: "reader-1");
        var otherRoom = NewRoom("H2.302", reader: "reader-2");
        var user = NewUser();
        var otherUser = NewUser("anna@example.com", "Anna");
        var first = NewBooking(room, user);
        var second = NewBooking(otherRoom, otherUser, End, End.AddHours(1));
        var cancelled = NewBooking(room, user, End.AddHours(2), End.AddHours(3));
        cancelled.Cancel();
        await SeedAsync(room, otherRoom, user, otherUser, first, second, cancelled);

        async Task<Guid[]> ListAsync(Guid? roomId, ListBookingsQuery query) =>
            (await Run<ListBookingsHandler, Result<IReadOnlyList<BookingDto>>>(h => h.HandleAsync(roomId, query, Ct)))
            .Value.Select(b => b.Id).ToArray();

        Assert.Equal([first.Id, second.Id, cancelled.Id], await ListAsync(null, new()));
        Assert.Equal([first.Id, second.Id], await ListAsync(null, new(ActiveOnly: true)));
        Assert.Equal([first.Id, cancelled.Id], await ListAsync(room.Id, new()));
        Assert.Equal([second.Id], await ListAsync(null, new(UserId: otherUser.Id)));
        // A time window with an offset other than UTC: 12:00+02:00 is 10:00 UTC, when the second booking starts.
        var from = End.ToOffset(TimeSpan.FromHours(2));
        Assert.Equal([second.Id], await ListAsync(null, new(from, from.AddHours(1))));
    }
}
