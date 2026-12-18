using RoomManagement.Domain.Authentication;
using RoomManagement.Domain.Users;

namespace RoomManagement.Application.Authentication;

/// <summary>Body of <c>POST /api/auth_nfc</c>: the one-time code and the id of the user it was issued to.</summary>
public sealed record NfcAuthRequest(string Code, Guid UserId);

/// <summary>
/// A newly issued code. The response that carries it is the only place the code is ever visible; the server
/// keeps just a hash. The code works until <see cref="ExpiresAt"/>.
/// </summary>
public sealed record OneTimeCodeDto(string Code, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt, int ExpiresInSeconds)
{
    public static OneTimeCodeDto From(OneTimeCode oneTimeCode, string code) => new(
        code,
        oneTimeCode.CreatedAt,
        oneTimeCode.ExpiresAt,
        (int)(oneTimeCode.ExpiresAt - oneTimeCode.CreatedAt).TotalSeconds);
}

/// <summary>The user that a successful NFC authentication belongs to.</summary>
public sealed record NfcAuthResult(Guid UserId, string DisplayName, UserRole Role)
{
    public static NfcAuthResult From(User user) => new(user.Id, user.DisplayName, user.Role);
}
