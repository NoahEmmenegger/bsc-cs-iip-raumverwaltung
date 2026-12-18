using FluentValidation;
using RoomManagement.Application.Authentication;
using RoomManagement.Application.Common;
using RoomManagement.Domain.Users;

namespace RoomManagement.Application.Users;

internal static class UserErrors
{
    public static Error NotFound(Guid id) => Error.NotFound("user_not_found", $"User '{id}' was not found.");

    public static Error EmailTaken(string email) =>
        Error.Conflict("user_email_taken", $"A user with email '{email}' already exists.");

    public static Error OwnAdminAccount() => Error.Conflict(
        "own_admin_account", "You cannot take the admin role from yourself or deactivate yourself; another admin has to.");

    public static Error CardInUse(CardId cardId, User holder) =>
        Error.Conflict("card_in_use", $"Card '{cardId}' is already assigned to user '{holder.DisplayName}' ({holder.Id}).");
}

public sealed class CreateUserHandler(
    IUserRepository users, IUnitOfWork unitOfWork, IClock clock, IValidator<CreateUserRequest> validator)
{
    public async Task<Result<UserDto>> HandleAsync(CreateUserRequest request, CancellationToken cancellationToken)
    {
        if (await validator.ValidateToErrorAsync(request, cancellationToken) is { } validationError)
            return validationError;

        var email = User.NormalizeEmail(request.Email);
        if (await users.EmailExistsAsync(email, cancellationToken))
            return UserErrors.EmailTaken(email);

        var cardId = request.CardId is null ? null : CardId.Create(request.CardId);
        if (cardId is not null && await users.GetByCardIdAsync(cardId, cancellationToken) is { } holder)
            return UserErrors.CardInUse(cardId, holder);

        var user = User.Create(email, request.DisplayName, request.Role, clock.UtcNow);
        if (cardId is not null)
            user.AssignCard(cardId);

        users.Add(user);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return UserDto.From(user);
    }
}

public sealed class GetUserHandler(IUserRepository users)
{
    public async Task<Result<UserDto>> HandleAsync(Guid id, CancellationToken cancellationToken)
    {
        var user = await users.GetByIdAsync(id, cancellationToken);
        return user is null ? UserErrors.NotFound(id) : UserDto.From(user);
    }
}

public sealed class ListUsersHandler(IUserRepository users)
{
    public async Task<IReadOnlyList<UserDto>> HandleAsync(ListUsersQuery query, CancellationToken cancellationToken)
    {
        var result = await users.ListAsync(query.ActiveOnly, query.Role, cancellationToken);
        return result.Select(UserDto.From).ToList();
    }
}

public sealed class UpdateUserHandler(
    IUserRepository users, IUnitOfWork unitOfWork, IValidator<UpdateUserRequest> validator)
{
    /// <param name="actingUserId">The admin who asks; they cannot give up their own role, so one admin always remains.</param>
    public async Task<Result<UserDto>> HandleAsync(
        Guid id, UpdateUserRequest request, Guid actingUserId, CancellationToken cancellationToken)
    {
        if (await validator.ValidateToErrorAsync(request, cancellationToken) is { } validationError)
            return validationError;

        var user = await users.GetByIdAsync(id, cancellationToken);
        if (user is null)
            return UserErrors.NotFound(id);

        if (user.Id == actingUserId && request.Role != UserRole.Admin)
            return UserErrors.OwnAdminAccount();

        user.Update(request.DisplayName, request.Role);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return UserDto.From(user);
    }
}

public sealed class DeactivateUserHandler(IUserRepository users, IUnitOfWork unitOfWork)
{
    /// <param name="actingUserId">The admin who asks; they cannot deactivate themselves.</param>
    public async Task<Result> HandleAsync(Guid id, Guid actingUserId, CancellationToken cancellationToken)
    {
        var user = await users.GetByIdAsync(id, cancellationToken);
        if (user is null)
            return UserErrors.NotFound(id);
        if (user.Id == actingUserId)
            return UserErrors.OwnAdminAccount();

        user.Deactivate();
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return Result.Success();
    }
}

/// <summary>Reactivates a deactivated user. Activating an active user changes nothing.</summary>
public sealed class ActivateUserHandler(IUserRepository users, IUnitOfWork unitOfWork)
{
    public async Task<Result> HandleAsync(Guid id, CancellationToken cancellationToken)
    {
        var user = await users.GetByIdAsync(id, cancellationToken);
        if (user is null)
            return UserErrors.NotFound(id);

        user.Activate();
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return Result.Success();
    }
}

/// <summary>
/// Assigns a card to a user. The PIN belongs to the card, so a different card starts without a PIN. Only the user
/// themselves or an admin may do this (see <see cref="UserAccessPolicy"/>).
/// </summary>
public sealed class AssignCardHandler(
    IUserRepository users,
    IUserPinRepository pins,
    IUnitOfWork unitOfWork,
    IValidator<AssignCardRequest> validator)
{
    /// <param name="actor">The logged-in user who asks, or null if the request has no valid login.</param>
    public async Task<Result> HandleAsync(
        Guid userId, AssignCardRequest request, Actor? actor, CancellationToken cancellationToken)
    {
        if (await validator.ValidateToErrorAsync(request, cancellationToken) is { } validationError)
            return validationError;

        var user = await users.GetByIdAsync(userId, cancellationToken);
        if (user is null)
            return UserErrors.NotFound(userId);
        if (UserAccessPolicy.CheckOwner(actor, user.Id) is { } denied)
            return denied;

        var cardId = CardId.Create(request.CardId);
        var holder = await users.GetByCardIdAsync(cardId, cancellationToken);
        if (holder is not null && holder.Id != user.Id)
            return UserErrors.CardInUse(cardId, holder);

        if (user.CardId != cardId && await pins.GetByUserIdAsync(user.Id, cancellationToken) is { } pin)
            pins.Remove(pin);

        user.AssignCard(cardId);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return Result.Success();
    }
}

/// <summary>
/// Removes a user's card, and with it their PIN. Only the user themselves or an admin may do this (see
/// <see cref="UserAccessPolicy"/>).
/// </summary>
public sealed class RemoveCardHandler(IUserRepository users, IUserPinRepository pins, IUnitOfWork unitOfWork)
{
    /// <param name="actor">The logged-in user who asks, or null if the request has no valid login.</param>
    public async Task<Result> HandleAsync(Guid userId, Actor? actor, CancellationToken cancellationToken)
    {
        var user = await users.GetByIdAsync(userId, cancellationToken);
        if (user is null)
            return UserErrors.NotFound(userId);
        if (UserAccessPolicy.CheckOwner(actor, user.Id) is { } denied)
            return denied;

        if (await pins.GetByUserIdAsync(user.Id, cancellationToken) is { } pin)
            pins.Remove(pin);

        user.RemoveCard();
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return Result.Success();
    }
}
