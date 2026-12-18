using RoomManagement.Domain.Authentication;

namespace RoomManagement.Application.Authentication;

public interface IOneTimeCodeRepository
{
    /// <returns>The user's code (a user has at most one), or null if none was ever issued to them.</returns>
    Task<OneTimeCode?> GetByUserIdAsync(Guid userId, CancellationToken cancellationToken);

    void Add(OneTimeCode code);
}
