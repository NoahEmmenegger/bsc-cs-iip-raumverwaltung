using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RoomManagement.Application.Authentication;
using RoomManagement.Application.Common;
using RoomManagement.Domain.Authentication;
using RoomManagement.Domain.Users;
using RoomManagement.Infrastructure.Persistence;

namespace RoomManagement.Infrastructure.Tests;

[Collection(PostgresCollection.Name)]
public class SessionRepositoryTests(PostgresFixture postgres) : DatabaseTestBase(postgres)
{
    private Task<ActiveSession?> FindActiveAsync(string tokenHash, DateTimeOffset now) =>
        InScope(sp => sp.GetRequiredService<ISessionRepository>().FindActiveAsync(tokenHash, now, Ct));

    private Task<int> CountAsync() => InScope(sp => sp.GetRequiredService<AppDbContext>().Sessions.CountAsync(Ct));

    private Task DeleteExpiredAsync(DateTimeOffset now) =>
        InScope(sp => sp.GetRequiredService<ISessionRepository>().DeleteExpiredAsync(now, Ct));

    private async Task<(User User, Session Session, string Token)> SeedSessionAsync(
        string email = "jan@example.com", DateTimeOffset? startedAt = null)
    {
        var user = NewUser(email);
        await SeedAsync(user);
        var session = Session.Start(user.Id, startedAt ?? Start, out var token);
        await SeedAsync(session);
        return (user, session, token);
    }

    // ---- the repository ----

    [Fact]
    public async Task Add_ThenGetByTokenHash_RoundTripsAllFields()
    {
        var user = NewUser();
        await SeedAsync(user);
        var session = Session.Start(user.Id, Start, out var token);

        await InScope(async sp =>
        {
            sp.GetRequiredService<ISessionRepository>().Add(session);
            await sp.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        });
        var loaded = await InScope(sp => sp.GetRequiredService<ISessionRepository>().GetByTokenHashAsync(Session.HashToken(token), Ct));

        Assert.NotNull(loaded);
        Assert.Equal(session.TokenHash, loaded.TokenHash);
        Assert.Equal(user.Id, loaded.UserId);
        Assert.Equal(Start, loaded.CreatedAt);
        Assert.Equal(Start.AddDays(7), loaded.ExpiresAt);
    }

    [Fact]
    public async Task OnlyTheHashOfTheToken_IsInTheDatabase()
    {
        var (_, _, token) = await SeedSessionAsync();

        var stored = await InScope(sp => sp.GetRequiredService<AppDbContext>().Database
            .SqlQuery<string>($"SELECT token_hash AS \"Value\" FROM sessions").ToListAsync(Ct));

        Assert.Equal([Session.HashToken(token)], stored);
        Assert.DoesNotContain(token, stored[0]);
    }

    [Fact]
    public async Task GetByTokenHash_FindsAnExpiredSessionToo_SoItCanBeRemoved()
    {
        var (_, session, _) = await SeedSessionAsync();

        var loaded = await InScope(sp => sp.GetRequiredService<ISessionRepository>().GetByTokenHashAsync(session.TokenHash, Ct));

        Assert.NotNull(loaded);
        Assert.Null(await InScope(sp => sp.GetRequiredService<ISessionRepository>().GetByTokenHashAsync("0".PadLeft(64, '0'), Ct)));
    }

    [Fact]
    public async Task Remove_DeletesOnlyThatSession()
    {
        var (user, session, _) = await SeedSessionAsync();
        var other = Session.Start(user.Id, Start, out _);
        await SeedAsync(other);

        await InScope(async sp =>
        {
            var sessions = sp.GetRequiredService<ISessionRepository>();
            sessions.Remove((await sessions.GetByTokenHashAsync(session.TokenHash, Ct))!);
            await sp.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        });

        Assert.Equal(1, await CountAsync());
        Assert.NotNull(await FindActiveAsync(other.TokenHash, Start));
        Assert.Null(await FindActiveAsync(session.TokenHash, Start));
    }

    [Fact]
    public async Task DeleteForUser_EndsEverySessionOfThatUser_AndNoOthers()
    {
        var (user, _, _) = await SeedSessionAsync();
        await SeedAsync(Session.Start(user.Id, Start, out _));
        var (_, other, _) = await SeedSessionAsync("anna@example.com");

        await InScope(sp => sp.GetRequiredService<ISessionRepository>().DeleteForUserAsync(user.Id, Ct));

        Assert.Equal(1, await CountAsync());
        Assert.NotNull(await FindActiveAsync(other.TokenHash, Start));
    }

    [Fact]
    public async Task DeletingTheUser_DeletesTheirSessions()
    {
        var (user, _, _) = await SeedSessionAsync();
        await SeedAsync(Session.Start(user.Id, Start, out _), Session.Start(user.Id, Start, out _));
        Assert.Equal(3, await CountAsync());

        await InScope(sp => sp.GetRequiredService<AppDbContext>().Database
            .ExecuteSqlInterpolatedAsync($"DELETE FROM users WHERE id = {user.Id}", Ct));

        Assert.Equal(0, await CountAsync());
    }

    [Fact]
    public async Task ASessionForAUserThatDoesNotExist_IsRefusedByTheDatabase()
    {
        var session = Session.Start(Guid.NewGuid(), Start, out _);

        await Assert.ThrowsAnyAsync<DbUpdateException>(() => SeedAsync(session));
    }

    // ---- finding the session of a request ----

    [Fact]
    public async Task FindActive_ReturnsTheSessionWithItsUser()
    {
        var (user, session, token) = await SeedSessionAsync();

        var found = await FindActiveAsync(Session.HashToken(token), Start.AddDays(1));

        Assert.NotNull(found);
        Assert.Equal(session.TokenHash, found.Session.TokenHash);
        Assert.Equal(session.ExpiresAt, found.Session.ExpiresAt);
        Assert.Equal(user.Id, found.User.Id);
        Assert.Equal("jan@example.com", found.User.Email);
        Assert.Equal("Jan", found.User.DisplayName);
    }

    [Fact]
    public async Task FindActive_ASessionIsGoodUntilTheMomentItExpires()
    {
        var (_, session, _) = await SeedSessionAsync();

        Assert.NotNull(await FindActiveAsync(session.TokenHash, session.ExpiresAt.AddTicks(-1)));
        Assert.Null(await FindActiveAsync(session.TokenHash, session.ExpiresAt));
        Assert.Null(await FindActiveAsync(session.TokenHash, session.ExpiresAt.AddDays(1)));
    }

    [Fact]
    public async Task FindActive_AnOffsetInTheTime_IsHandled()
    {
        var (_, session, _) = await SeedSessionAsync();
        var withOffset = new DateTimeOffset(Start.AddDays(1).DateTime.AddHours(2), TimeSpan.FromHours(2));

        Assert.NotNull(await FindActiveAsync(session.TokenHash, withOffset));
    }

    [Fact]
    public async Task FindActive_ASessionOfAnInactiveUser_IsNotFound()
    {
        var (user, session, _) = await SeedSessionAsync();
        await InScope(sp => sp.GetRequiredService<AppDbContext>().Database
            .ExecuteSqlInterpolatedAsync($"UPDATE users SET is_active = false WHERE id = {user.Id}", Ct));

        Assert.Null(await FindActiveAsync(session.TokenHash, Start));
    }

    [Fact]
    public async Task FindActive_UnknownHash_IsNotFound()
    {
        await SeedSessionAsync();

        Assert.Null(await FindActiveAsync(new string('a', 64), Start));
    }

    [Fact]
    public async Task FindActive_ReturnsTheSessionOfThatToken_NotAnotherOfTheSameUser()
    {
        var (user, first, _) = await SeedSessionAsync();
        var second = Session.Start(user.Id, Start.AddHours(1), out _);
        await SeedAsync(second);

        var found = await FindActiveAsync(second.TokenHash, Start);

        Assert.Equal(second.TokenHash, found!.Session.TokenHash);
        Assert.NotEqual(first.TokenHash, found.Session.TokenHash);
    }

    // ---- cleaning up ----

    [Fact]
    public async Task DeleteExpired_RemovesTheExpiredSessionsOfEveryone_AndKeepsTheOthers()
    {
        var (jan, _, _) = await SeedSessionAsync("jan@example.com", Start.AddDays(-30));
        var (_, annasExpired, _) = await SeedSessionAsync("anna@example.com", Start.AddDays(-8));
        var janStillValid = Session.Start(jan.Id, Start.AddDays(-1), out _); // expires in 6 days
        await SeedAsync(janStillValid);

        await DeleteExpiredAsync(Start);

        Assert.Equal(1, await CountAsync());
        Assert.NotNull(await FindActiveAsync(janStillValid.TokenHash, Start));
        Assert.Null(await InScope(sp => sp.GetRequiredService<ISessionRepository>().GetByTokenHashAsync(annasExpired.TokenHash, Ct)));
    }

    [Fact]
    public async Task DeleteExpired_ASessionIsDeletedAtTheMomentItExpires()
    {
        var (_, session, _) = await SeedSessionAsync();

        await DeleteExpiredAsync(session.ExpiresAt.AddTicks(-1));
        Assert.Equal(1, await CountAsync());

        await DeleteExpiredAsync(session.ExpiresAt);
        Assert.Equal(0, await CountAsync());
    }

    [Fact]
    public async Task DeleteExpired_WithNothingToDelete_IsFine()
    {
        await DeleteExpiredAsync(Start);

        Assert.Equal(0, await CountAsync());
    }
}
