using RoomManagement.Domain.Users;

namespace RoomManagement.Application.Users;

/// <param name="CardId">The user's NFC card; leave it out for a user without a card.</param>
public sealed record CreateUserRequest(string Email, string DisplayName, UserRole Role, string? CardId = null);

public sealed record UpdateUserRequest(string DisplayName, UserRole Role);

public sealed record AssignCardRequest(string CardId);

public sealed record ListUsersQuery(bool ActiveOnly = false, UserRole? Role = null);

public sealed record UserDto(
    Guid Id, string Email, string DisplayName, UserRole Role, string? CardId, bool IsActive, DateTimeOffset CreatedAt)
{
    public static UserDto From(User user) =>
        new(user.Id, user.Email, user.DisplayName, user.Role, user.CardId?.Value, user.IsActive, user.CreatedAt);
}
