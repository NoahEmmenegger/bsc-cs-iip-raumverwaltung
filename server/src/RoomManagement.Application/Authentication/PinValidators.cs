using FluentValidation;
using RoomManagement.Domain.Authentication;

namespace RoomManagement.Application.Authentication;

public sealed class SetPinRequestValidator : AbstractValidator<SetPinRequest>
{
    public SetPinRequestValidator()
    {
        RuleFor(x => x.PinHash)
            .Must(UserPin.IsWellFormed)
            .WithMessage($"The PIN hash must be {UserPin.ClientHashLength} hexadecimal characters (a SHA-256 hash).");
    }
}
