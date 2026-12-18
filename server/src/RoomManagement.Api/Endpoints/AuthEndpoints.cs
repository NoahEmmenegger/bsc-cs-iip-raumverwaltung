using RoomManagement.Api.Authentication;
using RoomManagement.Api.Errors;
using RoomManagement.Application.Authentication;
using RoomManagement.Domain.Authentication;

namespace RoomManagement.Api.Endpoints;

internal static class AuthEndpoints
{
    /// <summary>The path that NFC readers call to authenticate a user; it is deliberately not under <c>/api/v1</c>.</summary>
    public const string AuthNfcPath = "/api/auth_nfc";

    public static RouteGroupBuilder MapNfcCodeEndpoints(this RouteGroupBuilder api)
    {
        api.MapPost("/users/{userId:guid}/nfc-codes", async (Guid userId, IssueOneTimeCodeHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(userId, ct)).ToHttpResult(code => Results.Ok(code)))
            .WithTags("Authentication")
            .WithName("CreateNfcCode")
            .RequireAdmin()
            .WithSummary("Creates a one-time code that the user can authenticate with at an NFC reader.")
            .WithDescription(
                $"The code has {OneTimeCode.CodeLength} digits, is valid for {OneTimeCode.ValidFor.TotalSeconds} seconds and works once. " +
                "The response says when it expires (expiresAt). A new code replaces the user's previous one, which stops working. " +
                "This response is the only time the code is visible: the server keeps just a hash. " +
                "For admins. " +
                "Use the code with POST /api/auth_nfc. An unknown user is a 404, an inactive user a 409.")
            .Produces<OneTimeCodeDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return api;
    }

    public static IEndpointRouteBuilder MapNfcAuthEndpoint(this IEndpointRouteBuilder app)
    {
        app.MapPost(AuthNfcPath, async (NfcAuthRequest request, AuthenticateNfcHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(request, ct)).ToHttpResult(result => Results.Ok(result)))
            .WithTags("Authentication")
            .WithName("AuthenticateNfc")
            .WithSummary("Authenticates a user with a one-time code.")
            .WithDescription(
                "Body: the user's id and the code from POST /api/v1/users/{userId}/nfc-codes. " +
                "A right code that has not expired is used up and answers 200 with the user. " +
                "Every other case answers 401 'invalid_code' without saying why: unknown or inactive user, wrong code, " +
                $"expired, already used, or locked after {OneTimeCode.MaxFailedAttempts} wrong guesses. " +
                "A body that is not a code of the right shape is a 400.")
            .Produces<NfcAuthResult>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        return app;
    }
}
