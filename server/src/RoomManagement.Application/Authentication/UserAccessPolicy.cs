using RoomManagement.Application.Common;
using RoomManagement.Domain.Users;

namespace RoomManagement.Application.Authentication;

/// <summary>The logged-in user who asks for something.</summary>
public sealed record Actor(Guid UserId, UserRole Role);

/// <summary>
/// Who may do what. Everything that changes data, or shows data about a person, needs a login; whether that user may
/// do it depends on whose it is and on their role. An <see cref="UserRole.Admin"/> may do everything.
/// </summary>
/// <remarks>What a room's terminal does is not decided here: a terminal has no login, its user proves who they are by card and PIN.</remarks>
public static class UserAccessPolicy
{
    /// <summary>For what belongs to a user: only that user, an admin, or one of the <paramref name="otherRoles"/>.</summary>
    /// <param name="actor">The logged-in user who asks, or null if the request has no valid login.</param>
    /// <param name="ownerId">The user that the thing belongs to.</param>
    /// <returns>Null if the caller may go ahead; otherwise the error to answer with.</returns>
    public static Error? CheckOwner(Actor? actor, Guid ownerId, params UserRole[] otherRoles)
    {
        if (actor is null)
            return AuthErrors.LoginRequired();

        return actor.UserId == ownerId || HasRole(actor, otherRoles) ? null : AuthErrors.Forbidden();
    }

    /// <summary>For what belongs to nobody in particular: only an admin or one of the <paramref name="roles"/>.</summary>
    /// <inheritdoc cref="CheckOwner" path="/param[@name='actor']"/>
    /// <returns>Null if the caller may go ahead; otherwise the error to answer with.</returns>
    public static Error? CheckRole(Actor? actor, params UserRole[] roles)
    {
        if (actor is null)
            return AuthErrors.LoginRequired();

        return HasRole(actor, roles) ? null : AuthErrors.RoleRequired();
    }

    private static bool HasRole(Actor actor, UserRole[] roles) =>
        actor.Role == UserRole.Admin || roles.Contains(actor.Role);
}
