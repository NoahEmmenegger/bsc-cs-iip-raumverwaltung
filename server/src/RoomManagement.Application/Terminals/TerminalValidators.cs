using FluentValidation;
using RoomManagement.Domain.Authentication;
using RoomManagement.Domain.Users;

namespace RoomManagement.Application.Terminals;

public sealed class PinAuthRequestValidator : AbstractValidator<PinAuthRequest>
{
    public PinAuthRequestValidator()
    {
        // The domain owns the definition of a valid card id and its error messages.
        RuleFor(x => x.CardId).Custom((value, context) =>
        {
            if (!CardId.TryCreate(value, out _, out var error))
                context.AddFailure(error);
        });

        // A malformed hash is a mistake of the caller, not a guess: it is refused before anything is counted.
        RuleFor(x => x.PinHash)
            .Must(UserPin.IsWellFormed)
            .WithMessage($"The PIN hash must be {UserPin.ClientHashLength} hexadecimal characters (a SHA-256 hash).");
    }
}

public sealed class CheckInRequestValidator : AbstractValidator<CheckInRequest>
{
    public CheckInRequestValidator()
    {
        RuleFor(x => x.UserId).NotEmpty();
        // Leaving the booking out is fine; naming one that is all zeros is not. (NotEmpty would let it pass: for a
        // nullable Guid only null counts as empty.)
        RuleFor(x => x.BookingId)
            .Must(id => id != Guid.Empty).WithMessage("'Booking Id' must not be empty.")
            .When(x => x.BookingId is not null);
    }
}

public sealed class CheckOutRequestValidator : AbstractValidator<CheckOutRequest>
{
    public CheckOutRequestValidator()
    {
        RuleFor(x => x.UserId).NotEmpty();
    }
}
