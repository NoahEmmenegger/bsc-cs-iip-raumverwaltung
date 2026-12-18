using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RoomManagement.Application.Authentication;
using RoomManagement.Application.Common;
using RoomManagement.Domain.Authentication;
using RoomManagement.Domain.Users;
using RoomManagement.Infrastructure.Persistence;

namespace RoomManagement.Infrastructure.Tests;

[Collection(PostgresCollection.Name)]
public class UserCredentialRepositoryTests(PostgresFixture postgres) : DatabaseTestBase(postgres)
{
    private const string Email = "jan@example.com";
    private const string Password = "correct horse";

    private Task<UserCredential?> GetAsync(Guid userId) =>
        InScope(sp => sp.GetRequiredService<IUserCredentialRepository>().GetByUserIdAsync(userId, Ct));

    private Task AddAsync(UserCredential credential) => InScope(async sp =>
    {
        sp.GetRequiredService<IUserCredentialRepository>().Add(credential);
        await sp.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
    });

    private Task<string> HashAsync(string password) =>
        InScope(sp => Task.FromResult(sp.GetRequiredService<IPasswordHasher>().Hash(password)));

    /// <summary>A user who can log in.</summary>
    private async Task<User> SeedMemberAsync(string email = Email)
    {
        var user = NewUser(email);
        await SeedAsync(user, UserCredential.Create(user.Id, await HashAsync(Password), Start));
        return user;
    }

    private Task<Result<StartedSession>> LoginAsync(string password, string email = Email) =>
        Run<LoginHandler, Result<StartedSession>>(h => h.HandleAsync(new LoginRequest(email, password), Ct));

    // ---- the repository ----

    [Fact]
    public async Task Add_ThenGetByUserId_RoundTripsAllFields_AndThePasswordStillWorks()
    {
        var user = NewUser();
        await SeedAsync(user);
        var credential = UserCredential.Create(user.Id, await HashAsync(Password), Start);

        await AddAsync(credential);
        var loaded = await GetAsync(user.Id);

        Assert.NotNull(loaded);
        Assert.Equal(user.Id, loaded.UserId);
        Assert.Equal(credential.PasswordHash, loaded.PasswordHash);
        Assert.Equal(Start, loaded.SetAt);
        Assert.Equal(0, loaded.FailedAttempts);
        Assert.Null(loaded.LockedUntil);
        await InScope(sp =>
        {
            Assert.True(sp.GetRequiredService<IPasswordHasher>().Verify(Password, loaded.PasswordHash));
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task GetByUserId_UserWithoutAPassword_ReturnsNull()
    {
        var user = NewUser();
        await SeedAsync(user);

        Assert.Null(await GetAsync(user.Id));
        Assert.Null(await GetAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task Replace_ThenSaveChanges_PersistsTheNewPassword()
    {
        var user = await SeedMemberAsync("anna@example.com");

        await InScope(async sp =>
        {
            var credential = await sp.GetRequiredService<IUserCredentialRepository>().GetByUserIdAsync(user.Id, Ct);
            credential!.Replace("a-new-hash", Start.AddHours(1));
            await sp.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        });

        Assert.Equal("a-new-hash", (await GetAsync(user.Id))!.PasswordHash);
    }

    [Fact]
    public async Task TheAttemptsMadeOnALoadedCredential_ArePersistedBySaveChanges()
    {
        var user = await SeedMemberAsync();

        await InScope(async sp =>
        {
            var credential = await sp.GetRequiredService<IUserCredentialRepository>().GetByUserIdAsync(user.Id, Ct);
            for (var i = 0; i < UserCredential.MaxFailedAttempts; i++)
                credential!.RecordAttempt(passwordMatched: false, Start);
            await sp.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        });

        var reloaded = await GetAsync(user.Id);
        Assert.Equal(UserCredential.MaxFailedAttempts, reloaded!.FailedAttempts);
        Assert.Equal(Start.AddMinutes(15), reloaded.LockedUntil);
    }

    [Fact]
    public async Task DeletingTheUser_DeletesTheirPassword()
    {
        var user = await SeedMemberAsync();

        await InScope(sp => sp.GetRequiredService<AppDbContext>().Database
            .ExecuteSqlInterpolatedAsync($"DELETE FROM users WHERE id = {user.Id}", Ct));

        Assert.Null(await GetAsync(user.Id));
    }

    [Fact]
    public async Task ASecondPasswordForTheSameUser_ThrowsDataConflict()
    {
        var user = await SeedMemberAsync();

        var exception = await Assert.ThrowsAsync<DataConflictException>(
            async () => await AddAsync(UserCredential.Create(user.Id, await HashAsync("another one"), Start)));

        Assert.Equal("concurrent_update", exception.Code);
    }

    [Fact]
    public async Task APasswordForAUserThatDoesNotExist_IsRefusedByTheDatabase()
    {
        var credential = UserCredential.Create(Guid.NewGuid(), await HashAsync(Password), Start);

        await Assert.ThrowsAnyAsync<DbUpdateException>(() => AddAsync(credential));
    }

    // ---- concurrency: guesses made at the same moment cannot get past the limit ----

    [Fact]
    public async Task TwoRequestsCheckingTheSamePassword_OnlyTheFirstSaveSucceeds()
    {
        var user = await SeedMemberAsync();

        // Two requests that both load the credential before either has recorded its attempt.
        await using var first = Provider.CreateAsyncScope();
        await using var second = Provider.CreateAsyncScope();
        var firstCredential = await first.ServiceProvider.GetRequiredService<IUserCredentialRepository>().GetByUserIdAsync(user.Id, Ct);
        var secondCredential = await second.ServiceProvider.GetRequiredService<IUserCredentialRepository>().GetByUserIdAsync(user.Id, Ct);
        firstCredential!.RecordAttempt(passwordMatched: false, Start);
        secondCredential!.RecordAttempt(passwordMatched: false, Start);

        await first.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        var conflict = await Assert.ThrowsAsync<DataConflictException>(
            () => second.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct));

        Assert.Equal("concurrent_update", conflict.Code);
        Assert.Equal(1, (await GetAsync(user.Id))!.FailedAttempts); // the second attempt was refused, not lost
    }

    [Fact]
    public async Task ManyParallelWrongPasswords_NeverCountPastTheLimit_AndNeverGetIn()
    {
        var user = await SeedMemberAsync();

        var results = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => LoginAsync("wrong horse")));

        Assert.All(results, result => Assert.False(result.IsSuccess));
        Assert.All(results, result => Assert.Contains(result.Error!.Code, new[] { "invalid_credentials", "login_locked" }));
        var credential = (await GetAsync(user.Id))!;
        Assert.InRange(credential.FailedAttempts, 1, UserCredential.MaxFailedAttempts);
        Assert.Equal(credential.FailedAttempts == UserCredential.MaxFailedAttempts, credential.LockedUntil is not null);
        Assert.Equal(0, await InScope(sp => sp.GetRequiredService<AppDbContext>().Sessions.CountAsync(Ct)));
    }

    [Fact]
    public async Task WhileLocked_ManyParallelLoginsWithTheRightPassword_AreAllRefused()
    {
        var user = await SeedMemberAsync();
        for (var i = 0; i < UserCredential.MaxFailedAttempts; i++)
            await LoginAsync("wrong horse");

        var results = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => LoginAsync(Password)));

        Assert.All(results, result => Assert.Equal("login_locked", result.Error!.Code));
        Assert.Equal(UserCredential.MaxFailedAttempts, (await GetAsync(user.Id))!.FailedAttempts);
        Assert.Equal(0, await InScope(sp => sp.GetRequiredService<AppDbContext>().Sessions.CountAsync(Ct)));
    }

    [Fact]
    public async Task ParallelLoginsWithTheRightPassword_AllSucceed_EachWithASessionOfItsOwn()
    {
        await SeedMemberAsync();

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => LoginAsync(Password)));

        Assert.All(results, result => Assert.True(result.IsSuccess, result.Error?.Message));
        Assert.Equal(8, results.Select(r => r.Value.Token).Distinct().Count());
        Assert.Equal(8, await InScope(sp => sp.GetRequiredService<AppDbContext>().Sessions.CountAsync(Ct)));
    }

    [Fact]
    public async Task ARightPassword_ResetsTheCounterInTheDatabase()
    {
        var user = await SeedMemberAsync();
        for (var i = 0; i < 3; i++)
            await LoginAsync("wrong horse");
        Assert.Equal(3, (await GetAsync(user.Id))!.FailedAttempts);

        var result = await LoginAsync(Password);

        Assert.True(result.IsSuccess);
        Assert.Equal(0, (await GetAsync(user.Id))!.FailedAttempts);
    }

    [Fact]
    public async Task TheLock_IsKeptInTheDatabase()
    {
        var user = await SeedMemberAsync();
        for (var i = 0; i < UserCredential.MaxFailedAttempts; i++)
            await LoginAsync("wrong horse");

        var credential = await GetAsync(user.Id);
        var right = await LoginAsync(Password);

        Assert.True(credential!.IsLocked(DateTimeOffset.UtcNow));
        Assert.Equal("login_locked", right.Error!.Code);
    }
}
