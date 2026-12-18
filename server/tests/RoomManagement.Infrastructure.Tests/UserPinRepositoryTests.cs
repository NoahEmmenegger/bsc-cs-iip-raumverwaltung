using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RoomManagement.Application.Authentication;
using RoomManagement.Application.Common;
using RoomManagement.Application.Terminals;
using RoomManagement.Domain.Authentication;
using RoomManagement.Domain.Users;
using RoomManagement.Infrastructure.Persistence;

namespace RoomManagement.Infrastructure.Tests;

[Collection(PostgresCollection.Name)]
public class UserPinRepositoryTests(PostgresFixture postgres) : DatabaseTestBase(postgres)
{
    private const string Card = "04a2245b";
    private const string Reader = "reader-1";

    private static readonly string RightHash = TestPin.Hash(Card, "1234");
    private static readonly string WrongHash = TestPin.Hash(Card, "0000");

    private Task<UserPin?> GetAsync(Guid userId) =>
        InScope(sp => sp.GetRequiredService<IUserPinRepository>().GetByUserIdAsync(userId, Ct));

    private Task AddAsync(UserPin pin) => InScope(async sp =>
    {
        sp.GetRequiredService<IUserPinRepository>().Add(pin);
        await sp.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
    });

    /// <summary>A user who holds the card and has a PIN, and a room with the reader.</summary>
    private async Task<User> SeedUserWithPinAsync()
    {
        var user = NewUser(card: Card);
        await SeedAsync(user, UserPin.Create(user.Id, RightHash, Start), NewRoom(reader: Reader));
        return user;
    }

    private Task<Result<PinAuthResult>> AuthenticateAsync(string pinHash) =>
        Run<AuthenticatePinHandler, Result<PinAuthResult>>(
            h => h.HandleAsync(Reader, new PinAuthRequest(Card, pinHash), Ct));

    // ---- the repository ----

    [Fact]
    public async Task Add_ThenGetByUserId_RoundTripsAllFields_AndThePinStillWorks()
    {
        var user = NewUser(card: Card);
        await SeedAsync(user);
        var pin = UserPin.Create(user.Id, RightHash, Start);

        await AddAsync(pin);
        var loaded = await GetAsync(user.Id);

        Assert.NotNull(loaded);
        Assert.Equal(user.Id, loaded.UserId);
        Assert.Equal(pin.PinHash, loaded.PinHash);
        Assert.Equal(Start, loaded.SetAt);
        Assert.Equal(0, loaded.FailedAttempts);
        Assert.Null(loaded.LockedUntil);
        Assert.Equal(PinCheckResult.Verified, loaded.Check(RightHash, Start));
    }

    [Fact]
    public async Task GetByUserId_UserWithoutAPin_ReturnsNull()
    {
        var user = NewUser();
        await SeedAsync(user);

        Assert.Null(await GetAsync(user.Id));
        Assert.Null(await GetAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task TheAttemptsMadeOnALoadedPin_ArePersistedBySaveChanges()
    {
        var user = await SeedUserWithPinAsync();

        await InScope(async sp =>
        {
            var pin = await sp.GetRequiredService<IUserPinRepository>().GetByUserIdAsync(user.Id, Ct);
            for (var i = 0; i < UserPin.MaxFailedAttempts; i++)
                pin!.Check(WrongHash, Start);
            await sp.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        });

        var reloaded = await GetAsync(user.Id);
        Assert.Equal(UserPin.MaxFailedAttempts, reloaded!.FailedAttempts);
        Assert.Equal(Start.AddMinutes(15), reloaded.LockedUntil);
    }

    [Fact]
    public async Task Remove_DeletesThePin()
    {
        var user = await SeedUserWithPinAsync();

        await InScope(async sp =>
        {
            var pins = sp.GetRequiredService<IUserPinRepository>();
            pins.Remove((await pins.GetByUserIdAsync(user.Id, Ct))!);
            await sp.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        });

        Assert.Null(await GetAsync(user.Id));
    }

    [Fact]
    public async Task DeletingTheUser_DeletesTheirPin()
    {
        var user = await SeedUserWithPinAsync();

        await InScope(sp => sp.GetRequiredService<AppDbContext>().Database
            .ExecuteSqlInterpolatedAsync($"DELETE FROM users WHERE id = {user.Id}", Ct));

        Assert.Null(await GetAsync(user.Id));
    }

    [Fact]
    public async Task ASecondPinForTheSameUser_ThrowsDataConflict()
    {
        var user = await SeedUserWithPinAsync();

        var exception = await Assert.ThrowsAsync<DataConflictException>(
            () => AddAsync(UserPin.Create(user.Id, WrongHash, Start)));

        Assert.Equal("concurrent_update", exception.Code);
    }

    // ---- concurrency: guesses made at the same moment cannot get past the limit ----

    [Fact]
    public async Task TwoRequestsCheckingTheSamePin_OnlyTheFirstSaveSucceeds()
    {
        var user = await SeedUserWithPinAsync();

        // Two requests that both load the PIN before either has recorded its attempt.
        await using var first = Provider.CreateAsyncScope();
        await using var second = Provider.CreateAsyncScope();
        var firstPin = await first.ServiceProvider.GetRequiredService<IUserPinRepository>().GetByUserIdAsync(user.Id, Ct);
        var secondPin = await second.ServiceProvider.GetRequiredService<IUserPinRepository>().GetByUserIdAsync(user.Id, Ct);
        firstPin!.Check(WrongHash, Start);
        secondPin!.Check(WrongHash, Start);

        await first.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        var conflict = await Assert.ThrowsAsync<DataConflictException>(
            () => second.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct));

        Assert.Equal("concurrent_update", conflict.Code);
        Assert.Equal(1, (await GetAsync(user.Id))!.FailedAttempts); // the second attempt was refused, not lost
    }

    [Fact]
    public async Task ManyParallelWrongPins_NeverCountPastTheLimit_AndNeverGetIn()
    {
        var user = await SeedUserWithPinAsync();

        var results = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => AuthenticateAsync(WrongHash)));

        Assert.All(results, result =>
        {
            Assert.True(result.IsSuccess);
            Assert.False(result.Value.Granted);
            Assert.Null(result.Value.Ticket);
        });
        var pin = (await GetAsync(user.Id))!;
        Assert.InRange(pin.FailedAttempts, 1, UserPin.MaxFailedAttempts);
        Assert.Equal(pin.FailedAttempts == UserPin.MaxFailedAttempts, pin.LockedUntil is not null);
    }

    [Fact]
    public async Task WhileLocked_ManyParallelRightPins_AreAllRefused()
    {
        var user = await SeedUserWithPinAsync();
        for (var i = 0; i < UserPin.MaxFailedAttempts; i++)
            await AuthenticateAsync(WrongHash);
        Assert.True((await GetAsync(user.Id))!.IsLocked(DateTimeOffset.UtcNow));

        var results = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => AuthenticateAsync(RightHash)));

        Assert.All(results, result =>
        {
            Assert.False(result.Value.Granted);
            Assert.Equal(PinDenialReason.Locked, result.Value.Reason);
            Assert.Null(result.Value.Ticket);
        });
        Assert.Equal(UserPin.MaxFailedAttempts, (await GetAsync(user.Id))!.FailedAttempts);
    }

    [Fact]
    public async Task ARightPin_ResetsTheCounterInTheDatabase()
    {
        var user = await SeedUserWithPinAsync();
        for (var i = 0; i < 3; i++)
            await AuthenticateAsync(WrongHash);
        Assert.Equal(3, (await GetAsync(user.Id))!.FailedAttempts);

        var result = await AuthenticateAsync(RightHash);

        Assert.True(result.Value.Granted);
        Assert.Equal(0, (await GetAsync(user.Id))!.FailedAttempts);
    }

    [Fact]
    public async Task TwoPinsDefinedForTheSameUserAtOnce_LeaveExactlyOnePin_AndNothingFailsWithAnythingButAConflict()
    {
        var user = NewUser(card: Card);
        await SeedAsync(user);
        var hashA = TestPin.Hash(Card, "1111");
        var hashB = TestPin.Hash(Card, "2222");

        var outcomes = await Task.WhenAll(
            Capture(() => Run<SetPinHandler, Result>(h => h.HandleAsync(user.Id, new(hashA), AsAdmin, Ct))),
            Capture(() => Run<SetPinHandler, Result>(h => h.HandleAsync(user.Id, new(hashB), AsAdmin, Ct))));

        Assert.All(outcomes.OfType<Exception>(), exception =>
            Assert.Equal("concurrent_update", Assert.IsType<DataConflictException>(exception).Code));
        Assert.Equal(1, await InScope(sp => sp.GetRequiredService<AppDbContext>().UserPins.CountAsync(Ct)));
        Assert.NotNull(await GetAsync(user.Id));
    }

    private static async Task<Exception?> Capture(Func<Task> action)
    {
        try
        {
            await action();
            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }
}
