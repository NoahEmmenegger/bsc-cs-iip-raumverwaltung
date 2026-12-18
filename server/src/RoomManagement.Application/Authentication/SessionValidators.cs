using FluentValidation;
using RoomManagement.Domain.Authentication;
using RoomManagement.Domain.Common;
using RoomManagement.Domain.Users;

namespace RoomManagement.Application.Authentication;

public sealed class RegisterRequestValidator : AbstractValidator<RegisterRequest>
{
    public RegisterRequestValidator()
    {
        RuleFor(x => x.Email)
            .NotEmpty()
            .MaximumLength(User.MaxEmailLength)
            .Must(BeValidEmail).WithMessage("'{PropertyValue}' is not a valid email address.");

        RuleFor(x => x.DisplayName).NotEmpty().MaximumLength(User.MaxDisplayNameLength);

        // No rules about which characters a password needs: its length is what makes it hard to guess.
        RuleFor(x => x.Password)
            .NotEmpty()
            .MinimumLength(UserCredential.MinPasswordLength)
            .MaximumLength(UserCredential.MaxPasswordLength);
    }

    private static bool BeValidEmail(string? email)
    {
        try
        {
            User.NormalizeEmail(email);
            return true;
        }
        catch (DomainException)
        {
            return false;
        }
    }
}

/// <summary>
/// Only checks that something was sent. Whether the email looks like an email and how long a password has to be is
/// the business of registering: an account made under older rules must still be able to log in.
/// </summary>
public sealed class LoginRequestValidator : AbstractValidator<LoginRequest>
{
    public LoginRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().MaximumLength(User.MaxEmailLength);
        RuleFor(x => x.Password).NotEmpty().MaximumLength(UserCredential.MaxPasswordLength);
    }
}
