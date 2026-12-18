using RoomManagement.Application.Common;

namespace RoomManagement.Application.Authentication;

internal static class AuthErrors
{
    // Every way a login can fail (unknown or inactive user, a user without a password, a wrong password) is answered
    // the same way, so the answer does not tell a guesser which part was wrong.
    public static Error InvalidCredentials() =>
        Error.Unauthorized("invalid_credentials", "The email or the password is wrong.");

    public static Error LoginLocked(DateTimeOffset until) => Error.TooManyRequests(
        "login_locked", $"Too many failed login attempts. Try again after {until.ToUniversalTime():yyyy-MM-dd HH:mm:ss} UTC.");

    public static Error LoginRequired() =>
        Error.Unauthorized("login_required", "You have to be logged in to do this.");

    public static Error Forbidden() =>
        Error.Forbidden("forbidden", "This belongs to another user; your role does not allow you to do this for them.");

    public static Error RoleRequired() =>
        Error.Forbidden("forbidden", "Your role does not allow you to do this.");
}
