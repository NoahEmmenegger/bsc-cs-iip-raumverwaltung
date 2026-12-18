using RoomManagement.Api.Authentication;
using RoomManagement.Api.Errors;
using RoomManagement.Application.Authentication;

namespace RoomManagement.Api.Endpoints;

/// <summary>Register, log in, log out and ask who is logged in: the login of the web interface.</summary>
internal static class SessionEndpoints
{
    public static RouteGroupBuilder MapSessionEndpoints(this RouteGroupBuilder api)
    {
        var auth = api.MapGroup("/auth").WithTags("Authentication");

        // These answers are about one person and must not be stored by a cache that others can read.
        auth.AddEndpointFilter(async (invocation, next) =>
        {
            invocation.HttpContext.Response.Headers.CacheControl = "no-store";
            return await next(invocation);
        });

        auth.MapPost("/register", async (
                    RegisterRequest request, RegisterUserHandler handler, HttpContext context, CancellationToken ct) =>
                (await handler.HandleAsync(request, ct)).ToHttpResult(started =>
                {
                    SessionCookie.Append(context, started.Token, started.Session.ExpiresAt);
                    return Results.CreatedAtRoute("GetUser", new { id = started.Session.User.Id }, started.Session);
                }))
            .WithName("Register")
            .WithSummary("Creates an account with an email and a password and logs the new user in.")
            .WithDescription(
                "The account is a Member; the role cannot be chosen. The email must be unique (ignoring case), also " +
                "among users that were created without a password. The password has 8 to 128 characters and is " +
                "stored only as a salted hash. The answer is the user and the end of the session, and the session " +
                "cookie is set: HttpOnly, SameSite=Lax, and Secure when the site is served over HTTPS. The token " +
                "itself is never in a response body.")
            .Produces<SessionDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);

        auth.MapPost("/login", async (
                    LoginRequest request, LoginHandler handler, HttpContext context, CancellationToken ct) =>
                (await handler.HandleAsync(request, ct)).ToHttpResult(started =>
                {
                    SessionCookie.Append(context, started.Token, started.Session.ExpiresAt);
                    return Results.Ok(started.Session);
                }))
            .WithName("Login")
            .WithSummary("Logs in with an email and a password: sets the session cookie.")
            .WithDescription(
                "A session lasts 7 days. Whatever is wrong with the credentials (unknown or inactive user, a user " +
                "without a password, a wrong password) the answer is the same 401 'invalid_credentials'. After 5 wrong " +
                "passwords the account is locked for 15 minutes, even for the right password: 429 'login_locked'.")
            .Produces<SessionDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        auth.MapPost("/logout", async (HttpContext context, LogoutHandler handler, CancellationToken ct) =>
                (await handler.HandleAsync(context.Request.Cookies[SessionCookie.Name], ct)).ToHttpResult(() =>
                {
                    SessionCookie.Delete(context);
                    return Results.NoContent();
                }))
            .WithName("Logout")
            .WithSummary("Ends the session and removes the cookie. Logging out without a session is not an error.")
            .Produces(StatusCodes.Status204NoContent);

        auth.MapGet("/me", (HttpContext context, GetCurrentSessionHandler handler) =>
                handler.Handle(context.GetSession()).ToHttpResult(session => Results.Ok(session)))
            .WithName("GetCurrentSession")
            .WithSummary("Tells who is logged in and until when.")
            .WithDescription(
                "Needs the session cookie. Without a valid one (none, unknown, expired, or its user was deactivated) " +
                "the answer is 401 'login_required'.")
            .Produces<SessionDto>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        return api;
    }
}
