using FluentValidation;
using RoomManagement.Application.Common;
using RoomManagement.Application.Users;
using RoomManagement.Domain.Authentication;

namespace RoomManagement.Application.Authentication;

internal static class PinErrors
{
    public static Error CardRequired(Guid userId) =>
        Error.Conflict("card_required", $"User '{userId}' has no card yet; assign a card before defining a PIN.");
}

/// <summary>
/// Defines the PIN of a user, replacing the one they had. The PIN belongs to the user's card, so a user without a card
/// cannot have one. Only the user themselves or an admin may do this (see <see cref="UserAccessPolicy"/>): the PIN is
/// what a terminal asks for after the card, so whoever can set it can use the card.
/// </summary>
public sealed class SetPinHandler(
    IUserRepository users,
    IUserPinRepository pins,
    IUnitOfWork unitOfWork,
    IClock clock,
    IValidator<SetPinRequest> validator)
{
    /// <param name="actor">The logged-in user who asks, or null if the request has no valid login.</param>
    public async Task<Result> HandleAsync(
        Guid userId, SetPinRequest request, Actor? actor, CancellationToken cancellationToken)
    {
        if (await validator.ValidateToErrorAsync(request, cancellationToken) is { } validationError)
            return validationError;

        var user = await users.GetByIdAsync(userId, cancellationToken);
        if (user is null)
            return UserErrors.NotFound(userId);
        if (UserAccessPolicy.CheckOwner(actor, user.Id) is { } denied)
            return denied;
        if (user.CardId is null)
            return PinErrors.CardRequired(user.Id);

        var now = clock.UtcNow;
        var pin = await pins.GetByUserIdAsync(user.Id, cancellationToken);
        if (pin is null)
            pins.Add(UserPin.Create(user.Id, request.PinHash, now));
        else
            pin.Replace(request.PinHash, now);

        await unitOfWork.SaveChangesAsync(cancellationToken);

        return Result.Success();
    }
}
