using System.Security.Claims;
using RoomManagement.Application.Authentication;
using RoomManagement.Domain.Users;

namespace RoomManagement.Api.Authentication;

/// <summary>Who the request is from, as <see cref="SessionMiddleware"/> found out.</summary>
internal static class CurrentUser
{
    private const string SessionItem = "RoomManagement.Session";

    /// <summary>The logged-in user with their role, or null if the request has no valid login.</summary>
    public static Actor? GetActor(this ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
        && Enum.TryParse<UserRole>(user.FindFirstValue(ClaimTypes.Role), out var role)
            ? new Actor(id, role)
            : null;

    /// <summary>The session the request belongs to, or null if it has no valid login.</summary>
    public static SessionDto? GetSession(this HttpContext context) =>
        context.Items.TryGetValue(SessionItem, out var session) ? session as SessionDto : null;

    internal static void SetSession(this HttpContext context, SessionDto session) =>
        context.Items[SessionItem] = session;
}
