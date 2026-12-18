using FluentValidation;
using RoomManagement.Application.Common;
using RoomManagement.Application.Users;
using RoomManagement.Domain.Authentication;

namespace RoomManagement.Application.Authentication;

internal static class OneTimeCodeErrors
{
    // Every way a code can fail (unknown or inactive user, no code, wrong, expired, used up, locked) is
    // answered the same way, so the answer does not tell a guesser which part was wrong.
    public static Error Invalid() =>
        Error.Unauthorized("invalid_code", "The code is invalid, has expired or has already been used.");

    public static Error UserInactive(Guid userId) =>
        Error.Conflict("user_inactive", $"User '{userId}' is inactive and cannot get a code.");
}

/// <summary>Issues a new one-time code for a user. A code the user still had stops working.</summary>
public sealed class IssueOneTimeCodeHandler(
    IUserRepository users, IOneTimeCodeRepository codes, IUnitOfWork unitOfWork, IClock clock)
{
    public async Task<Result<OneTimeCodeDto>> HandleAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await users.GetByIdAsync(userId, cancellationToken);
        if (user is null)
            return UserErrors.NotFound(userId);
        if (!user.IsActive)
            return OneTimeCodeErrors.UserInactive(user.Id);

        var now = clock.UtcNow;
        var oneTimeCode = await codes.GetByUserIdAsync(user.Id, cancellationToken);

        string code;
        if (oneTimeCode is null)
        {
            oneTimeCode = OneTimeCode.Issue(user.Id, now, out code);
            codes.Add(oneTimeCode);
        }
        else
        {
            oneTimeCode.Reissue(now, out code);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);

        return OneTimeCodeDto.From(oneTimeCode, code);
    }
}

/// <summary>
/// Authenticates a user with the one-time code that was issued to them. A right code that has not expired is used
/// up; a wrong guess is counted against the code, which is locked after too many of them.
/// </summary>
public sealed class AuthenticateNfcHandler(
    IUserRepository users,
    IOneTimeCodeRepository codes,
    IUnitOfWork unitOfWork,
    IClock clock,
    IValidator<NfcAuthRequest> validator)
{
    /// <returns>The user, or an <see cref="ErrorType.Unauthorized"/> error whatever the reason for refusing was.</returns>
    public async Task<Result<NfcAuthResult>> HandleAsync(NfcAuthRequest request, CancellationToken cancellationToken)
    {
        if (await validator.ValidateToErrorAsync(request, cancellationToken) is { } validationError)
            return validationError;

        var user = await users.GetByIdAsync(request.UserId, cancellationToken);
        var oneTimeCode = await codes.GetByUserIdAsync(request.UserId, cancellationToken);
        var now = clock.UtcNow;

        // A code that is expired, used up or locked has nothing left to record, whatever is sent.
        if (user is not { IsActive: true } || oneTimeCode is null || !oneTimeCode.IsRedeemable(now))
            return OneTimeCodeErrors.Invalid();

        var redeemed = oneTimeCode.TryRedeem(request.Code, now);

        try
        {
            // Stores that the code was used up or that a wrong guess was made.
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (DataConflictException)
        {
            // Another request changed the same code at the same moment, and may have used it up already.
            // Whichever request the database accepted first wins; this one is refused.
            return OneTimeCodeErrors.Invalid();
        }

        return redeemed ? NfcAuthResult.From(user) : OneTimeCodeErrors.Invalid();
    }
}
