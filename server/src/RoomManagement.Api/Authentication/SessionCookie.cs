namespace RoomManagement.Api.Authentication;

/// <summary>
/// The cookie that holds the token of a session. A script on the page cannot read it (<c>HttpOnly</c>), it is only sent
/// along with requests that the site itself makes or that follow a link (<c>SameSite=Lax</c>, so another site cannot make
/// the browser send it with a request of its own), and it is only sent over HTTPS where the site is served over HTTPS.
/// </summary>
internal static class SessionCookie
{
    public const string Name = "rv_session";

    public static void Append(HttpContext context, string token, DateTimeOffset expiresAt) =>
        context.Response.Cookies.Append(Name, token, Options(context, expiresAt));

    public static void Delete(HttpContext context) =>
        context.Response.Cookies.Delete(Name, Options(context, expiresAt: null));

    // Secure follows the scheme of the request. Behind the client's proxy the API itself sees plain HTTP; the scheme
    // the browser used arrives in X-Forwarded-Proto (see UseForwardedHeaders in Program.cs).
    private static CookieOptions Options(HttpContext context, DateTimeOffset? expiresAt) => new()
    {
        HttpOnly = true,
        Secure = context.Request.IsHttps,
        SameSite = SameSiteMode.Lax,
        Path = "/",
        Expires = expiresAt,
    };
}
