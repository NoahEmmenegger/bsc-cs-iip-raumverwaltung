using System.Security.Claims;
using RoomManagement.Application.Authentication;

namespace RoomManagement.Api.Authentication;

/// <summary>
/// Recognizes the user of a request by the session cookie. A request without a valid session is not an error here: it
/// is simply anonymous, and the handlers decide what an anonymous caller may do.
/// </summary>
/// <remarks>
/// This is deliberately not an ASP.NET Core authentication scheme: those bring data protection with them (a key ring
/// that is created at startup, with warnings that its keys are not kept outside the container), and nothing here is
/// encrypted. The cookie holds a random token that is looked up by its hash. <c>HttpContext.User</c> is set like a scheme
/// would set it, so authorization policies can be added later without changing this.
/// </remarks>
internal sealed class SessionMiddleware(RequestDelegate next)
{
    private const string AuthenticationType = "Session";

    public async Task InvokeAsync(HttpContext context, SessionAuthenticator authenticator)
    {
        // No cookie, no work: requests without a login (those of the terminals, for one) cost no query. Nor do the
        // pages that are not the API (health checks, the documentation) that the browser sends the cookie to as well.
        if (context.Request.Path.StartsWithSegments("/api")
            && context.Request.Cookies.TryGetValue(SessionCookie.Name, out var token)
            && !string.IsNullOrEmpty(token)
            && await authenticator.AuthenticateAsync(token, context.RequestAborted) is { } session)
        {
            context.SetSession(session);
            context.User = new ClaimsPrincipal(new ClaimsIdentity(
                [
                    new Claim(ClaimTypes.NameIdentifier, session.User.Id.ToString()),
                    new Claim(ClaimTypes.Email, session.User.Email),
                    new Claim(ClaimTypes.Name, session.User.DisplayName),
                    new Claim(ClaimTypes.Role, session.User.Role.ToString()),
                ],
                AuthenticationType));
        }
        // An unknown, expired or inactive user's token is no login either: the request goes on as an anonymous one.

        await next(context);
    }
}
