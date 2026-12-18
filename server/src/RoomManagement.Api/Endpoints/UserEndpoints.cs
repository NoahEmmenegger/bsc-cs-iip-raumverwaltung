using System.Security.Claims;
using RoomManagement.Api.Authentication;
using RoomManagement.Api.Errors;
using RoomManagement.Application.Authentication;
using RoomManagement.Application.Users;
using RoomManagement.Domain.Users;

namespace RoomManagement.Api.Endpoints;

internal static class UserEndpoints
{
    public static RouteGroupBuilder MapUserEndpoints(this RouteGroupBuilder api)
    {
        var users = api.MapGroup("/users").WithTags("Users");

        users.MapGet("/", async (bool? activeOnly, UserRole? role, ListUsersHandler handler, CancellationToken ct) =>
                Results.Ok(await handler.HandleAsync(new ListUsersQuery(activeOnly ?? false, role), ct)))
            .WithName("ListUsers")
            .RequireRole(UserRole.FacilityManager)
            .WithDescription("For facility managers and admins.")
            .WithSummary("Lists users, ordered by display name; optionally only active ones and/or one role.")
            .Produces<IReadOnlyList<UserDto>>();

        users.MapGet("/{id:guid}", async (Guid id, GetUserHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(id, ct)).ToHttpResult(user => Results.Ok(user)))
            .WithName("GetUser")
            .RequireRole(UserRole.FacilityManager)
            .WithDescription("For facility managers and admins.")
            .WithSummary("Gets one user.")
            .Produces<UserDto>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        users.MapPost("/", async (CreateUserRequest request, CreateUserHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(request, ct))
                .ToHttpResult(user => Results.CreatedAtRoute("GetUser", new { id = user.Id }, user)))
            .WithName("CreateUser")
            .RequireAdmin()
            .WithDescription("For admins. Everyone else creates their own account with POST /auth/register.")
            .WithSummary("Creates a user, optionally with an NFC card. The email must be unique (ignoring case); a card belongs to at most one user.")
            .Produces<UserDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);

        users.MapPut("/{id:guid}", async (
                    Guid id, UpdateUserRequest request, ClaimsPrincipal user, UpdateUserHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(id, request, user.GetActor()!.UserId, ct)).ToHttpResult(updated => Results.Ok(updated)))
            .WithName("UpdateUser")
            .RequireAdmin()
            .WithDescription("For admins; this is how someone becomes a Member, FacilityManager or Admin. It takes effect with the " +
                "user's next request. Admins cannot give up their own admin role (409 'own_admin_account').")
            .WithSummary("Replaces a user's display name and role. Their card and active state are kept.")
            .Produces<UserDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        users.MapPut("/{id:guid}/card", async (
                    Guid id, AssignCardRequest request, ClaimsPrincipal user, AssignCardHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(id, request, user.GetActor(), ct)).ToHttpResult(() => Results.NoContent()))
            .WithName("AssignCard")
            .WithSummary("Assigns an NFC card to the user, replacing their current one (a different card starts without a PIN). A card belongs to at most one user.")
            .WithDescription(
                "For the user themselves and admins: 401 'login_required' without a login, 403 'forbidden' as someone else.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        users.MapDelete("/{id:guid}/card", async (
                    Guid id, ClaimsPrincipal user, RemoveCardHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(id, user.GetActor(), ct)).ToHttpResult(() => Results.NoContent()))
            .WithName("RemoveCard")
            .WithSummary("Removes the user's NFC card (and with it their PIN), e.g. when it is lost. The card can then be assigned to another user.")
            .WithDescription(
                "For the user themselves and admins: 401 'login_required' without a login, 403 'forbidden' as someone else.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        users.MapPut("/{id:guid}/pin", async (
                    Guid id, SetPinRequest request, ClaimsPrincipal user, SetPinHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(id, request, user.GetActor(), ct)).ToHttpResult(() => Results.NoContent()))
            .WithName("SetPin")
            .WithSummary("Defines the user's PIN for the room terminals, replacing their current one.")
            .WithDescription(
                "Body: the SHA-256 hash of \"{cardId}:{pin}\" as 64 hexadecimal characters (the card id as stored, " +
                "lowercase); the API never sees the PIN. The PIN belongs to the card: a user without a card gets a 409 " +
                "'card_required', and assigning a different card or removing the card deletes the PIN. A new PIN " +
                "resets the failed attempts and lifts a lock. For the user themselves and admins: 401 " +
                "'login_required' without a login, 403 'forbidden' as someone else.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        users.MapDelete("/{id:guid}", async (
                    Guid id, ClaimsPrincipal user, DeactivateUserHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(id, user.GetActor()!.UserId, ct)).ToHttpResult(() => Results.NoContent()))
            .WithName("DeactivateUser")
            .RequireAdmin()
            .WithDescription("For admins. Admins cannot deactivate themselves (409 'own_admin_account').")
            .WithSummary("Deactivates a user. The user and their bookings are kept.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        users.MapPost("/{id:guid}/activate", async (Guid id, ActivateUserHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(id, ct)).ToHttpResult(() => Results.NoContent()))
            .WithName("ActivateUser")
            .RequireAdmin()
            .WithDescription("For admins.")
            .WithSummary("Reactivates a deactivated user.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return api;
    }
}
