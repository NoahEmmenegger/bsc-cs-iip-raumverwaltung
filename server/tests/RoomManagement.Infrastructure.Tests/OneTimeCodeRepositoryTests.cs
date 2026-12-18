using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RoomManagement.Application.Authentication;
using RoomManagement.Application.Common;
using RoomManagement.Domain.Authentication;
using RoomManagement.Infrastructure.Persistence;

namespace RoomManagement.Infrastructure.Tests;

[Collection(PostgresCollection.Name)]
public class OneTimeCodeRepositoryTests(PostgresFixture postgres) : DatabaseTestBase(postgres)
{
    private Task<OneTimeCode?> GetAsync(Guid userId) =>
        InScope(sp => sp.GetRequiredService<IOneTimeCodeRepository>().GetByUserIdAsync(userId, Ct));

    private Task AddAsync(OneTimeCode code) => InScope(async sp =>
    {
        sp.GetRequiredService<IOneTimeCodeRepository>().Add(code);
        await sp.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
    });

    [Fact]
    public async Task Add_ThenGetByUserId_RoundTripsAllFields()
    {
        var user = NewUser();
        await SeedAsync(user);
        var oneTimeCode = OneTimeCode.Issue(user.Id, Start, out _);

        await AddAsync(oneTimeCode);
        var loaded = await GetAsync(user.Id);

        Assert.NotNull(loaded);
        Assert.Equal(oneTimeCode.Id, loaded.Id);
        Assert.Equal(user.Id, loaded.UserId);
        Assert.Equal(oneTimeCode.CodeHash, loaded.CodeHash);
        Assert.Equal(Start, loaded.CreatedAt);
        Assert.Equal(Start + OneTimeCode.ValidFor, loaded.ExpiresAt);
        Assert.Null(loaded.UsedAt);
        Assert.Equal(0, loaded.FailedAttempts);
    }

    [Fact]
    public async Task GetByUserId_UserWithoutACode_ReturnsNull()
    {
        var user = NewUser();
        await SeedAsync(user);

        Assert.Null(await GetAsync(user.Id));
        Assert.Null(await GetAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task ChangesToALoadedCode_ArePersistedBySaveChanges()
    {
        var user = NewUser();
        await SeedAsync(user);
        var oneTimeCode = OneTimeCode.Issue(user.Id, Start, out var code);
        await SeedAsync(oneTimeCode);

        await InScope(async sp =>
        {
            var loaded = await sp.GetRequiredService<IOneTimeCodeRepository>().GetByUserIdAsync(user.Id, Ct);
            Assert.False(loaded!.TryRedeem(code == "000000" ? "000001" : "000000", Start));
            await sp.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        });
        Assert.Equal(1, (await GetAsync(user.Id))!.FailedAttempts);

        await InScope(async sp =>
        {
            var loaded = await sp.GetRequiredService<IOneTimeCodeRepository>().GetByUserIdAsync(user.Id, Ct);
            Assert.True(loaded!.TryRedeem(code, Start.AddSeconds(5)));
            await sp.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        });

        var reloaded = await GetAsync(user.Id);
        Assert.Equal(Start.AddSeconds(5), reloaded!.UsedAt);
        Assert.False(reloaded.IsRedeemable(Start.AddSeconds(6)));
    }

    [Fact]
    public async Task Reissue_ReplacesTheStoredCode_InTheSameRow()
    {
        var user = NewUser();
        await SeedAsync(user);
        var oneTimeCode = OneTimeCode.Issue(user.Id, Start, out _);
        await SeedAsync(oneTimeCode);

        await InScope(async sp =>
        {
            var loaded = await sp.GetRequiredService<IOneTimeCodeRepository>().GetByUserIdAsync(user.Id, Ct);
            loaded!.Reissue(Start.AddSeconds(30), out _);
            await sp.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        });

        var reloaded = await GetAsync(user.Id);
        Assert.Equal(oneTimeCode.Id, reloaded!.Id);
        Assert.Equal(Start.AddSeconds(30), reloaded.CreatedAt);
        Assert.Equal(1, await InScope(sp => sp.GetRequiredService<AppDbContext>().OneTimeCodes.CountAsync(Ct)));
    }

    [Fact]
    public async Task Add_SecondCodeForTheSameUser_ThrowsDataConflict()
    {
        var user = NewUser();
        await SeedAsync(user);
        await AddAsync(OneTimeCode.Issue(user.Id, Start, out _));

        var exception = await Assert.ThrowsAsync<DataConflictException>(
            () => AddAsync(OneTimeCode.Issue(user.Id, Start, out _)));

        Assert.Equal("concurrent_update", exception.Code);
    }

    [Fact]
    public async Task TwoRequestsUsingTheSameCode_OnlyTheFirstSaveSucceeds()
    {
        var user = NewUser();
        await SeedAsync(user);
        await SeedAsync(OneTimeCode.Issue(user.Id, Start, out var code));

        // Two requests that both load the code while it is still unused.
        await using var first = Provider.CreateAsyncScope();
        await using var second = Provider.CreateAsyncScope();
        var firstCode = await first.ServiceProvider.GetRequiredService<IOneTimeCodeRepository>().GetByUserIdAsync(user.Id, Ct);
        var secondCode = await second.ServiceProvider.GetRequiredService<IOneTimeCodeRepository>().GetByUserIdAsync(user.Id, Ct);
        Assert.True(firstCode!.TryRedeem(code, Start));
        Assert.True(secondCode!.TryRedeem(code, Start));

        await first.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        var conflict = await Assert.ThrowsAsync<DataConflictException>(
            () => second.ServiceProvider.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct));

        Assert.Equal("concurrent_update", conflict.Code);
    }

    [Fact]
    public async Task ManyParallelRequestsWithTheRightCode_AuthenticateExactlyOnce()
    {
        var user = NewUser();
        await SeedAsync(user);
        var issued = await Run<IssueOneTimeCodeHandler, Result<OneTimeCodeDto>>(h => h.HandleAsync(user.Id, Ct));
        var request = new NfcAuthRequest(issued.Value.Code, user.Id);

        var results = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ =>
            Run<AuthenticateNfcHandler, Result<NfcAuthResult>>(h => h.HandleAsync(request, Ct))));

        Assert.Single(results, r => r.IsSuccess);
        Assert.All(results.Where(r => !r.IsSuccess), r =>
        {
            Assert.Equal(ErrorType.Unauthorized, r.Error!.Type);
            Assert.Equal("invalid_code", r.Error.Code);
        });
        Assert.NotNull((await GetAsync(user.Id))!.UsedAt);
    }

    [Fact]
    public async Task DeletingTheUser_DeletesTheirCode()
    {
        var user = NewUser();
        await SeedAsync(user);
        await SeedAsync(OneTimeCode.Issue(user.Id, Start, out _));

        await InScope(sp => sp.GetRequiredService<AppDbContext>().Database
            .ExecuteSqlInterpolatedAsync($"DELETE FROM users WHERE id = {user.Id}", Ct));

        Assert.Null(await GetAsync(user.Id));
    }
}
