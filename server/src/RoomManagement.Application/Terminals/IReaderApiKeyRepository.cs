using RoomManagement.Domain.Authentication;
using RoomManagement.Domain.Rooms;

namespace RoomManagement.Application.Terminals;

public interface IReaderApiKeyRepository
{
    Task<ReaderApiKey?> GetByReaderIdAsync(ReaderId readerId, CancellationToken cancellationToken);

    /// <param name="keyHash">Hash as returned by <see cref="ReaderApiKey.HashKey"/>.</param>
    Task<ReaderApiKey?> GetByKeyHashAsync(string keyHash, CancellationToken cancellationToken);

    void Add(ReaderApiKey apiKey);

    void Remove(ReaderApiKey apiKey);
}
