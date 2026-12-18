using RoomManagement.Application.Authentication;
using RoomManagement.Domain.Users;

namespace RoomManagement.Application.Tests;

/// <summary>Callers for the handlers that ask who is calling.</summary>
public static class TestActors
{
    /// <summary>An admin who is nobody in particular: may do everything, so a test can look at something else.</summary>
    public static readonly Actor Admin = new(Guid.NewGuid(), UserRole.Admin);

    public static Actor As(User user) => new(user.Id, user.Role);
}
