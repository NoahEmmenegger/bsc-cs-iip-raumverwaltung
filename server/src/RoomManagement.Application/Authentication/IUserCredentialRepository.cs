using RoomManagement.Domain.Authentication;

namespace RoomManagement.Application.Authentication;

public interface IUserCredentialRepository
{
    /// <returns>The user's credential, or null if they cannot log in.</returns>
    /// <remarks>Tracked on purpose: checking a password records the attempt on it, and the handler saves that.</remarks>
    Task<UserCredential?> GetByUserIdAsync(Guid userId, CancellationToken cancellationToken);

    void Add(UserCredential credential);
}
