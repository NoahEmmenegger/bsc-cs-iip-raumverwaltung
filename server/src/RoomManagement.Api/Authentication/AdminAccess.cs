using RoomManagement.Api.Errors;
using RoomManagement.Application.Authentication;
using RoomManagement.Application.Common;
using RoomManagement.Domain.Users;

namespace RoomManagement.Api.Authentication;

/// <summary>
/// The access rules that an endpoint can state about itself. What depends on the data (whose card or booking it is)
/// is decided in the handlers; both ask <see cref="UserAccessPolicy"/>.
/// </summary>
internal static class AdminAccess
{
    /// <summary>Only a logged-in admin.</summary>
    public static RouteHandlerBuilder RequireAdmin(this RouteHandlerBuilder route) => route.RequireRole();

    /// <summary>Only a logged-in admin, or a user with one of the <paramref name="otherRoles"/>.</summary>
    public static RouteHandlerBuilder RequireRole(this RouteHandlerBuilder route, params UserRole[] otherRoles) =>
        route.Require(context => UserAccessPolicy.CheckRole(context.HttpContext.User.GetActor(), otherRoles));

    /// <summary>
    /// Only the logged-in user named by the route value <paramref name="routeParameter"/>, an admin, or a user with one
    /// of the <paramref name="otherRoles"/>.
    /// </summary>
    public static RouteHandlerBuilder RequireSelfOrRole(
        this RouteHandlerBuilder route, string routeParameter, params UserRole[] otherRoles) =>
        route.Require(context =>
        {
            // The route constraint (:guid) has already made sure that this parses.
            var userId = Guid.Parse((string)context.HttpContext.Request.RouteValues[routeParameter]!);
            return UserAccessPolicy.CheckOwner(context.HttpContext.User.GetActor(), userId, otherRoles);
        });

    private static RouteHandlerBuilder Require(
        this RouteHandlerBuilder route, Func<EndpointFilterInvocationContext, Error?> check)
    {
        route.AddEndpointFilter(async (context, next) =>
            check(context) is { } denied ? denied.ToProblem() : await next(context));

        return route
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);
    }
}
