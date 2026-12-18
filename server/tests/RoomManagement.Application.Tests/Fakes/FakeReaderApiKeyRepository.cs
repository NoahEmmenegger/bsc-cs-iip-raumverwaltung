using RoomManagement.Application.Terminals;
using RoomManagement.Domain.Authentication;
using RoomManagement.Domain.Rooms;

namespace RoomManagement.Application.Tests.Fakes;

public sealed class FakeReaderApiKeyRepository : IReaderApiKeyRepository
{
    public List<ReaderApiKey> Items { get; } = [];

    public Task<ReaderApiKey?> GetByReaderIdAsync(ReaderId readerId, CancellationToken cancellationToken) =>
        Task.FromResult(Items.FirstOrDefault(k => k.ReaderId == readerId));

    public Task<ReaderApiKey?> GetByKeyHashAsync(string keyHash, CancellationToken cancellationToken) =>
        Task.FromResult(Items.FirstOrDefault(k => k.KeyHash == keyHash));

    public void Add(ReaderApiKey apiKey) => Items.Add(apiKey);

    public void Remove(ReaderApiKey apiKey) => Items.Remove(apiKey);
}
