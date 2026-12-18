using RoomManagement.Application.Users;

namespace RoomManagement.Application.Authentication;

/// <summary>Body of <c>POST /api/v1/auth/register</c>.</summary>
/// <param name="Email">Unique (ignoring case); the user logs in with it.</param>
/// <param name="Password">8 to 128 characters. Only a salted hash of it is stored.</param>
public sealed record RegisterRequest(string Email, string DisplayName, string Password)
{
    // A record prints all its properties; the password must not end up in a log that way.
    public override string ToString() => $"RegisterRequest {{ Email = {Email}, DisplayName = {DisplayName}, Password = *** }}";
}

/// <summary>Body of <c>POST /api/v1/auth/login</c>.</summary>
public sealed record LoginRequest(string Email, string Password)
{
    public override string ToString() => $"LoginRequest {{ Email = {Email}, Password = *** }}";
}

/// <summary>Who is logged in, and until when. The answer of register, login and <c>GET /api/v1/auth/me</c>.</summary>
public sealed record SessionDto(UserDto User, DateTimeOffset ExpiresAt);

/// <summary>
/// A session that was just started. The API puts <see cref="Token"/> into the cookie and answers with
/// <see cref="Session"/> only: the token is never part of a response body, so a script on the page cannot read it.
/// </summary>
public sealed record StartedSession(SessionDto Session, string Token)
{
    public override string ToString() => $"StartedSession {{ Session = {Session}, Token = *** }}";
}
