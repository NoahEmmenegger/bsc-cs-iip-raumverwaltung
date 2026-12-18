using FluentValidation;
using RoomManagement.Application.Common;
using RoomManagement.Application.Users;
using RoomManagement.Domain.Authentication;
using RoomManagement.Domain.Common;
using RoomManagement.Domain.Users;

namespace RoomManagement.Application.Authentication;

/// <summary>The admin that the configuration names (<c>Admin:Email</c> and <c>Admin:Password</c>).</summary>
public sealed record AdminAccount(string Email, string Password)
{
    public override string ToString() => $"AdminAccount {{ Email = {Email}, Password = *** }}";
}

public sealed class AdminAccountValidator : AbstractValidator<AdminAccount>
{
    public AdminAccountValidator()
    {
        // The domain owns the definition of a valid email address and its error messages.
        RuleFor(x => x.Email).Custom((value, context) =>
        {
            try
            {
                User.NormalizeEmail(value);
            }
            catch (DomainException ex)
            {
                context.AddFailure(ex.Message);
            }
        });
        RuleFor(x => x.Password)
            .NotEmpty()
            .MinimumLength(UserCredential.MinPasswordLength)
            .MaximumLength(UserCredential.MaxPasswordLength);
    }
}

/// <summary>
/// Makes sure that the configured admin exists and can log in; run when the API starts. Without it nobody could be the
/// first admin, since only an admin can give someone a role.
/// </summary>
/// <remarks>
/// The configuration decides: a user who already has the email becomes an active admin with the configured password.
/// If their password was a different one, it is replaced and they are logged out everywhere, so that whoever registered
/// that address earlier does not end up as admin. Changing the configured password is also how a lost one is reset.
/// </remarks>
public sealed class EnsureAdminHandler(
    IUserRepository users,
    IUserCredentialRepository credentials,
    ISessionRepository sessions,
    IPasswordHasher hasher,
    IUnitOfWork unitOfWork,
    IClock clock,
    IValidator<AdminAccount> validator)
{
    /// <summary>The display name of an admin who is created here.</summary>
    public const string DisplayName = "Administrator";

    public async Task<Result> HandleAsync(AdminAccount account, CancellationToken cancellationToken)
    {
        if (await validator.ValidateToErrorAsync(account, cancellationToken) is { } validationError)
            return validationError;

        var now = clock.UtcNow;
        var email = User.NormalizeEmail(account.Email);
        var user = await users.GetByEmailAsync(email, cancellationToken);
        if (user is null)
        {
            user = User.Create(email, DisplayName, UserRole.Admin, now);
            users.Add(user);
        }
        else
        {
            user.Update(user.DisplayName, UserRole.Admin);
            user.Activate();
        }

        var credential = await credentials.GetByUserIdAsync(user.Id, cancellationToken);
        if (credential is null)
        {
            credentials.Add(UserCredential.Create(user.Id, hasher.Hash(account.Password), now));
        }
        else if (!hasher.Verify(account.Password, credential.PasswordHash))
        {
            credential.Replace(hasher.Hash(account.Password), now);
            await sessions.DeleteForUserAsync(user.Id, cancellationToken);
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);

        return Result.Success();
    }
}
