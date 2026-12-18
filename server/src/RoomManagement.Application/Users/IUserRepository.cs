using RoomManagement.Domain.Users;

namespace RoomManagement.Application.Users;

public interface IUserRepository
{
    Task<User?> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    /// <returns>The user whose card has this id, or null if no user has it.</returns>
    Task<User?> GetByCardIdAsync(CardId cardId, CancellationToken cancellationToken);

    /// <param name="normalizedEmail">Email as returned by <see cref="User.NormalizeEmail"/>.</param>
    Task<bool> EmailExistsAsync(string normalizedEmail, CancellationToken cancellationToken);

    /// <param name="normalizedEmail">Email as returned by <see cref="User.NormalizeEmail"/>.</param>
    /// <returns>The user with this email, or null if no user has it.</returns>
    Task<User?> GetByEmailAsync(string normalizedEmail, CancellationToken cancellationToken);

    /// <returns>The matching users ordered by display name, then email.</returns>
    Task<IReadOnlyList<User>> ListAsync(bool activeOnly, UserRole? role, CancellationToken cancellationToken);

    void Add(User user);
}
