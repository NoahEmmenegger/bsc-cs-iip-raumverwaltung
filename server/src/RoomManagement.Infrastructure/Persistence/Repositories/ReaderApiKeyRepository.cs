using Microsoft.EntityFrameworkCore;
using RoomManagement.Application.Terminals;
using RoomManagement.Domain.Authentication;
using RoomManagement.Domain.Rooms;

namespace RoomManagement.Infrastructure.Persistence.Repositories;

internal sealed class ReaderApiKeyRepository(AppDbContext db) : IReaderApiKeyRepository
{
    public Task<ReaderApiKey?> GetByReaderIdAsync(ReaderId readerId, CancellationToken cancellationToken) =>
        db.ReaderApiKeys.SingleOrDefaultAsync(k => k.ReaderId == readerId, cancellationToken);

    public Task<ReaderApiKey?> GetByKeyHashAsync(string keyHash, CancellationToken cancellationToken) =>
        db.ReaderApiKeys.SingleOrDefaultAsync(k => k.KeyHash == keyHash, cancellationToken);

    public void Add(ReaderApiKey apiKey) => db.ReaderApiKeys.Add(apiKey);

    public void Remove(ReaderApiKey apiKey) => db.ReaderApiKeys.Remove(apiKey);
}
