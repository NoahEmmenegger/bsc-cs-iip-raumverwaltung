using Microsoft.Extensions.DependencyInjection;
using RoomManagement.Application.Common;
using RoomManagement.Application.Terminals;
using RoomManagement.Domain.Authentication;
using RoomManagement.Domain.Rooms;

namespace RoomManagement.Infrastructure.Tests;

[Collection(PostgresCollection.Name)]
public class ReaderApiKeyRepositoryTests(PostgresFixture postgres) : DatabaseTestBase(postgres)
{
    private static readonly ReaderId Reader = ReaderId.Create("3f2a9c1e-7b4d-4e8a-9c0f-1a2b3c4d5e6f");

    private Task<ReaderApiKey?> FindAsync(string key) => InScope(sp =>
        sp.GetRequiredService<IReaderApiKeyRepository>().GetByKeyHashAsync(ReaderApiKey.HashKey(key), Ct));

    [Fact]
    public async Task AKey_IsStored_Renewed_AndRemoved()
    {
        var first = (await Run<CreateReaderApiKeyHandler, Result<ReaderApiKeyDto>>(h => h.HandleAsync(Reader.Value, Ct))).Value;
        Assert.Equal(Reader, (await FindAsync(first.ApiKey))!.ReaderId);

        var second = (await Run<CreateReaderApiKeyHandler, Result<ReaderApiKeyDto>>(h => h.HandleAsync(Reader.Value, Ct))).Value;
        Assert.Null(await FindAsync(first.ApiKey));
        Assert.Equal(Reader, (await FindAsync(second.ApiKey))!.ReaderId);

        var removed = await Run<RemoveReaderApiKeyHandler, Result>(h => h.HandleAsync(Reader.Value, Ct));
        Assert.True(removed.IsSuccess);
        Assert.Null(await FindAsync(second.ApiKey));
    }

    [Fact]
    public async Task TwoFirstKeysForOneReader_AreAConflict()
    {
        await SeedAsync(ReaderApiKey.Issue(Reader, Start, out _));

        var exception = await Assert.ThrowsAsync<DataConflictException>(() => InScope(async sp =>
        {
            sp.GetRequiredService<IReaderApiKeyRepository>().Add(ReaderApiKey.Issue(Reader, Start, out _));
            await sp.GetRequiredService<IUnitOfWork>().SaveChangesAsync(Ct);
        }));

        Assert.Equal("concurrent_update", exception.Code);
    }
}
