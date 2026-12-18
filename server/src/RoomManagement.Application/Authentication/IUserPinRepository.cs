using RoomManagement.Domain.Authentication;

namespace RoomManagement.Application.Authentication;

public interface IUserPinRepository
{
    /// <returns>The user's PIN (tracked, so that changes to it are saved), or null if they have not defined one.</returns>
    Task<UserPin?> GetByUserIdAsync(Guid userId, CancellationToken cancellationToken);

    void Add(UserPin pin);

    void Remove(UserPin pin);
}
