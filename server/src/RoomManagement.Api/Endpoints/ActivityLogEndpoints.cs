using System.Security.Claims;
using RoomManagement.Api.Authentication;
using RoomManagement.Api.Errors;
using RoomManagement.Application.Auditing;

namespace RoomManagement.Api.Endpoints;

internal static class ActivityLogEndpoints
{
    public static RouteGroupBuilder MapActivityLogEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/activity-log", async (
                    string? entityType, string? entityId, Guid? actorUserId, DateTimeOffset? from, DateTimeOffset? to,
                    int? limit, ClaimsPrincipal user, ListActivityLogHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(
                    new ListActivityLogQuery(entityType, entityId, actorUserId, from, to, limit), user.GetActor(), ct))
                .ToHttpResult(list => Results.Ok(list)))
            .WithTags("Activity log")
            .WithName("ListActivityLog")
            .WithSummary("Lists what happened to bookings, invoices, rooms and users, the newest first.")
            .WithDescription(
                "Every change of these is logged when it is saved: who did it (including the user verified by a " +
                "terminal ticket), what, to which thing, and when. Entries cannot be changed or deleted. Only for admins; " +
                "at most 'limit' entries (default 100, at most 1000).")
            .Produces<IReadOnlyList<ActivityLogEntryDto>>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        return api;
    }
}
